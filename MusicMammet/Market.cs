using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MusicMammet;

/// <summary>The market board listing that gets you one roll for the least gil.</summary>
/// <param name="Price">What you pay for the whole listing, before tax: listings can't be split.</param>
/// <param name="Quantity">How many rolls the listing holds (nearly always 1).</param>
/// <param name="Tax">The market board's tax on top of the price.</param>
/// <param name="World">The world it is on.</param>
/// <param name="SeenAt">When a player last sent that world's listings to Universalis; null if unknown.</param>
public sealed record Listing(long Price, int Quantity, long Tax, string World, DateTimeOffset? SeenAt);

/// <summary>One roll's price on a data center or world; no listing means nobody is selling it there.</summary>
public sealed record RollPrice(Listing? Cheapest, DateTime FetchedAt);

/// <summary>
/// Market board prices from Universalis, kept in memory per data center or world. Nothing is fetched unless
/// <see cref="Refresh"/> is called. Universalis allows 25 requests a second and 100 items per request; this sends one
/// request at a time, at most 4 a second, and waits when told to (429 Retry-After, up to 2 minutes).
/// </summary>
public sealed class Market : IDisposable
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(5);
    private const int ItemsPerRequest = 100;
    private const string Fields = "items.listings.pricePerUnit,items.listings.quantity,items.listings.tax,items.listings.worldName," +
                                  "items.listings.worldID,items.lastUploadTime,items.worldUploadTimes,unresolvedItems";

    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly CancellationTokenSource cts = new();
    private readonly object gate = new();
    private readonly Dictionary<string, Dictionary<uint, RollPrice>> prices = new();
    private Task running = Task.CompletedTask;
    private DateTime notBefore = DateTime.MinValue;
    private volatile string problem = "";
    private volatile int version;

    public Market() => http.DefaultRequestHeaders.UserAgent.ParseAdd("MusicMammet/1.0");

    public bool Running => !running.IsCompleted;
    /// <summary>Why the last fetch failed, or empty.</summary>
    public string Problem => problem;
    /// <summary>Goes up whenever a price changes.</summary>
    public int Version => version;

    public RollPrice? Get(string where, uint itemId)
    {
        lock (gate)
            return prices.TryGetValue(where, out var byItem) ? byItem.GetValueOrDefault(itemId) : null;
    }

    /// <summary>When the oldest of these prices was fetched, or null when one is missing.</summary>
    public DateTime? OldestFetch(IEnumerable<string> places, IReadOnlyCollection<uint> items)
    {
        DateTime? oldest = null;
        foreach (var where in places)
            foreach (var id in items)
            {
                if (Get(where, id) is not { } p)
                    return null;
                if (oldest == null || p.FetchedAt < oldest)
                    oldest = p.FetchedAt;
            }
        return oldest;
    }

    /// <summary>
    /// Fetches the prices older than <see cref="MaxAge"/> in the background, or all of them when forced. Does nothing
    /// while a fetch runs, or (unless forced) for a few minutes after one failed.
    /// </summary>
    public void Refresh(IReadOnlyList<string> places, IReadOnlyCollection<uint> items, bool force = false)
    {
        var now = DateTime.UtcNow;
        if (Running || cts.IsCancellationRequested || (!force && now < notBefore))
            return;
        var due = places.Distinct()
            .Select(where => (Where: where, Items: items.Where(i => force || Get(where, i) is not { } p || now - p.FetchedAt > MaxAge).ToList()))
            .Where(d => d.Items.Count > 0)
            .ToList();
        if (due.Count > 0)
            running = Task.Run(() => Run(due));
    }

    /// <summary>Don't wait out an earlier failure: another world was picked.</summary>
    public void RetryNow() => notBefore = DateTime.MinValue;

    private async Task Run(List<(string Where, List<uint> Items)> due)
    {
        try
        {
            var missing = 0;
            foreach (var (where, items) in due)
                foreach (var chunk in items.Chunk(ItemsPerRequest))
                {
                    var body = await Request(where, chunk).ConfigureAwait(false);
                    var got = Parse(body, where, chunk, DateTime.UtcNow);
                    lock (gate)
                    {
                        if (!prices.TryGetValue(where, out var byItem))
                            prices[where] = byItem = new Dictionary<uint, RollPrice>();
                        foreach (var (id, price) in got)
                            byItem[id] = price;
                    }
                    version++;
                    missing += chunk.Length - got.Count;
                    await Task.Delay(250, cts.Token).ConfigureAwait(false);
                }
            // Without the wait, prices it keeps leaving out would be asked for again and again.
            problem = missing > 0 ? $"Universalis left out {missing} prices" : "";
            notBefore = missing > 0 ? DateTime.UtcNow + RetryAfterFailure : DateTime.MinValue;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // The plugin is unloading.
        }
        catch (Exception e)
        {
            problem = e.Message;
            notBefore = DateTime.UtcNow + RetryAfterFailure;
        }
    }

    private async Task<string> Request(string where, uint[] ids)
    {
        // A single id would answer with the item itself instead of {"items": {...}}, so it is sent twice.
        var list = string.Join(",", ids.Length == 1 ? [ids[0], ids[0]] : ids);
        var url = $"https://universalis.app/api/v2/{Uri.EscapeDataString(where)}/{list}?listings=20&entries=0&fields={Fields}";
        for (var attempt = 1; ; attempt++)
        {
            var wait = TimeSpan.FromSeconds(3 * attempt);
            string error;
            try
            {
                using var reply = await http.GetAsync(url, cts.Token).ConfigureAwait(false);
                if (reply.IsSuccessStatusCode)
                    return await reply.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
                error = $"Universalis answered with error {(int)reply.StatusCode}";
                if (reply.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    wait = reply.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(30);
                    if (wait > TimeSpan.FromMinutes(2))
                        throw new InvalidOperationException("Universalis is asking for a longer break");
                }
                else if ((int)reply.StatusCode is >= 400 and < 500 and not 408)
                    throw new InvalidOperationException(error); // asking again won't change the answer
            }
            catch (HttpRequestException)
            {
                error = "Universalis can't be reached";
            }
            catch (OperationCanceledException) when (!cts.IsCancellationRequested)
            {
                error = "Universalis took too long to answer";
            }
            if (attempt == 3)
                throw new InvalidOperationException(error);
            await Task.Delay(wait, cts.Token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads a Universalis reply. Items it answered for, or said it has no market for, get a price (perhaps with no
    /// listing); an item missing from the reply gets none, so it isn't mistaken for one nobody sells.
    /// </summary>
    public static Dictionary<uint, RollPrice> Parse(string json, string where, IReadOnlyCollection<uint> asked, DateTime now)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var result = new Dictionary<uint, RollPrice>();
        if (root.TryGetProperty("unresolvedItems", out var none) && none.ValueKind == JsonValueKind.Array)
            foreach (var e in none.EnumerateArray())
                if (uint.TryParse(e.ToString(), out var id) && asked.Contains(id))
                    result[id] = new RollPrice(null, now);
        if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object)
            foreach (var p in items.EnumerateObject())
                if (uint.TryParse(p.Name, out var id) && asked.Contains(id))
                    result[id] = new RollPrice(Cheapest(p.Value, where), now);
        return result;
    }

    private static Listing? Cheapest(JsonElement item, string where)
    {
        if (!item.TryGetProperty("listings", out var listings) || listings.ValueKind != JsonValueKind.Array)
            return null;
        Listing? best = null;
        foreach (var l in listings.EnumerateArray())
        {
            var quantity = (int)Number(l, "quantity");
            var price = Number(l, "pricePerUnit") * quantity;
            if (price <= 0 || (best != null && price >= best.Price))
                continue;
            // A data center's reply names each listing's world and when each world was last seen; a world's has one time.
            var world = l.TryGetProperty("worldName", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString()! : where;
            var seen = item.TryGetProperty("worldUploadTimes", out var times) && times.ValueKind == JsonValueKind.Object
                ? Number(times, Number(l, "worldID").ToString())
                : Number(item, "lastUploadTime");
            best = new Listing(price, quantity, Number(l, "tax"), world, seen > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(seen) : null);
        }
        return best;
    }

    private static long Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    public void Dispose()
    {
        cts.Cancel();
        http.Dispose();
    }
}
