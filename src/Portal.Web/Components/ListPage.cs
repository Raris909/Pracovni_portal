using System.Net.Http.Json;

namespace Portal.Web.Components;

public sealed class ListPage
{
    public const int Size = 20;
    public int Offset { get; private set; }
    public bool HasNext { get; private set; }

    // One extra row gives us the next-page flag without a separate count query.
    public static string Url(string path, int offset) =>
        $"{path}{(path.Contains('?') ? '&' : '?')}offset={offset}&limit={Size + 1}";

    public async Task<List<T>> ReadAsync<T>(HttpResponseMessage response, int offset)
    {
        response.EnsureSuccessStatusCode();
        var rows = await response.Content.ReadFromJsonAsync<List<T>>() ?? [];
        Offset = offset;
        HasNext = rows.Count > Size;
        if (HasNext)
            rows.RemoveRange(Size, rows.Count - Size);
        return rows;
    }
}
