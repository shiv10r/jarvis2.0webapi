using System.Globalization;
using System.Text;
using Jarvis.Api.Endpoints;
using Jarvis.Contracts;

namespace Jarvis.Api.Services;

public static class Paging
{
    public static IResult Page<T>(HttpContext ctx, IReadOnlyList<T> items, int limit, string? cursor)
    {
        if (limit is < 1 or > 100) return Problems.Validation(ctx, "limit", "limit must be 1 to 100");
        var offset = 0;
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
                if (!int.TryParse(decoded, NumberStyles.None, CultureInfo.InvariantCulture, out offset) || offset < 0)
                    return Problems.Validation(ctx, "cursor", "cursor is invalid");
            }
            catch (FormatException) { return Problems.Validation(ctx, "cursor", "cursor is invalid"); }
        }

        var page = items.Skip(offset).Take(limit).ToList();
        var next = offset + limit < items.Count ? Encode(offset + limit) : null;
        return Results.Ok(new Page<T>(page, next));
    }

    private static string Encode(int offset) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(offset.ToString(CultureInfo.InvariantCulture)));
}
