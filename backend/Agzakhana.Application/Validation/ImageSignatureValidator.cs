namespace Agzakhana.Application.Validation;

/// <summary>
/// Validates uploaded image payloads against known magic-byte file signatures
/// (JPEG, PNG, WebP) so spoofed Content-Type headers are rejected before
/// forwarding bytes to upstream Vision APIs.
/// </summary>
public static class ImageSignatureValidator
{
    public static bool HasValidSignature(ReadOnlySpan<byte> bytes, string contentType)
    {
        if (bytes.Length < 12)
        {
            return false;
        }

        return contentType.ToLowerInvariant() switch
        {
            // JPEG: FF D8 FF
            "image/jpeg" => bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
            // PNG: 89 50 4E 47 0D 0A 1A 0A
            "image/png" => bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
                           bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A,
            // WebP: RIFF....WEBP
            "image/webp" => bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
                            bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50,
            _ => false
        };
    }
}
