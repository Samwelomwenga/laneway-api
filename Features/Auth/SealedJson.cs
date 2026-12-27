using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Laneway.Api;

public sealed class SealedJson<T>(IDataProtectionProvider protection, string purpose)
    where T : class
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly IDataProtector _protector = protection.CreateProtector(purpose);

    public static int BytesOf(string text) => JsonEncodedText.Encode(text, Json.Encoder).EncodedUtf8Bytes.Length;

    public string Seal(T value) => _protector.Protect(JsonSerializer.Serialize(value, Json));

    /// <summary>Null when the text is missing or Laneway didn't seal it. The caller checks any expiry inside.</summary>
    public T? Open(string? text)
    {
        try
        {
            return string.IsNullOrEmpty(text) ? null : JsonSerializer.Deserialize<T>(_protector.Unprotect(text));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            return null;
        }
    }
}
