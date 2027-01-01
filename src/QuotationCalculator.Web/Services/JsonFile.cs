using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Forms;
using QuotationCalculator.Web.Data;

namespace QuotationCalculator.Web.Services;

/// <summary>
/// Reading a JSON file that a person chooses on a page. Such a file comes from outside, so it is accepted completely or
/// not at all. A problem is a message key with the place in the file as its argument.
/// </summary>
internal static class JsonFile
{
    public const int MaxBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new(SuiteExportData.Json) { AllowDuplicateProperties = false, MaxDepth = 8 };

    /// <summary>The bytes of the chosen file, or null when it is larger than <see cref="MaxBytes"/>.</summary>
    public static async Task<ReadOnlyMemory<byte>?> BytesAsync(IBrowserFile file)
    {
        if (file.Size > MaxBytes)
        {
            return null;
        }

        using var memory = new MemoryStream();
        await using (var stream = file.OpenReadStream(MaxBytes))
        {
            await stream.CopyToAsync(memory);
        }

        return memory.ToArray();
    }

    /// <param name="bytes">The file, or null for one that is too large.</param>
    /// <param name="format">The value that the field "format" must have.</param>
    /// <param name="versionField">The name of the field that has the version.</param>
    /// <param name="version">The only version that is read.</param>
    /// <param name="texts">The first part of the message keys, such as "costs.file".</param>
    /// <param name="invalidPlace">The first place that breaks the limits of the format, such as "costs[2].unitCost", or null.</param>
    public static (T? File, string? Problem, string? Place) Read<T>(ReadOnlyMemory<byte>? bytes, string format, string versionField, int version, string texts,
        Func<T, string?> invalidPlace)
        where T : class
    {
        if (bytes is not { Length: <= MaxBytes } content)
        {
            return (null, texts + ".tooLarge", null);
        }

        if (content.Span.StartsWith(Encoding.UTF8.Preamble))
        {
            content = content[Encoding.UTF8.Preamble.Length..];
        }

        try
        {
            // The format and version first, so that another file gets a reason that a person can act on.
            using (var document = JsonDocument.Parse(content, new JsonDocumentOptions { MaxDepth = Json.MaxDepth }))
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("format", out var name) || name.ValueKind != JsonValueKind.String || name.GetString() != format)
                {
                    return (null, texts + ".otherFormat", null);
                }

                if (!document.RootElement.TryGetProperty(versionField, out var value) || value.ValueKind != JsonValueKind.Number
                    || !value.TryGetInt32(out var number) || number != version)
                {
                    return (null, texts + ".otherVersion", null);
                }
            }

            var file = JsonSerializer.Deserialize<T>(content.Span, Json)!;
            return invalidPlace(file) is { } place ? (null, texts + ".invalid", place) : (file, null, null);
        }
        catch (JsonException e)
        {
            return string.IsNullOrEmpty(e.Path) || e.Path == "$" ? (null, texts + ".notJson", null) : (null, texts + ".invalid", Shorten(e.Path));
        }
        catch (InvalidOperationException)
        {
            // Text that is not valid UTF-16, such as half of a surrogate pair.
            return (null, texts + ".notJson", null);
        }
    }

    private static string Shorten(string path) => path.Length <= 100 ? path.TrimStart('$', '.') : path[..100].TrimStart('$', '.') + "…";
}
