using System.Runtime.InteropServices.WindowsRuntime;
using ClozeFlashcards.Core;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ClozeFlashcards.App.Services;

public static class PictureDownloader
{
    private const int MaxBytes = 15 * 1024 * 1024;
    private const uint MaxSide = 800; // Cards show pictures at 320 px, so this stays sharp on high-DPI screens.

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = MaxBytes };

    /// <summary>Gets the full picture, or Google's thumbnail when the original site refuses or sends something else.</summary>
    public static async Task<Picture?> GetAsync(PictureResult picture)
    {
        foreach (var address in new[] { picture.Original, picture.Thumbnail })
        {
            if (address is null) continue;
            try
            {
                var data = await LoadAsync(address);
                if (GetExtension(data) is { } extension) return await ShrinkAsync(extension, data);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or FormatException or UriFormatException) { }
        }
        return null;
    }

    public static Task<byte[]> LoadAsync(string address) => address.StartsWith("data:", StringComparison.Ordinal)
        ? Task.FromResult(Convert.FromBase64String(address[(address.IndexOf(',') + 1)..]))
        : Http.GetByteArrayAsync(address);

    private static string? GetExtension(ReadOnlySpan<byte> data) =>
        data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "jpg"
        : data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? "png"
        : data.StartsWith("GIF8"u8) ? "gif"
        : data.Length > 12 && data.StartsWith("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8) ? "webp"
        : null;

    private static async Task<Picture> ShrinkAsync(string extension, byte[] data)
    {
        if (extension == "gif") return new(extension, data); // Re-encoding would lose the animation.
        try
        {
            using var input = new InMemoryRandomAccessStream();
            await input.WriteAsync(data.AsBuffer());
            input.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(input);
            var longest = Math.Max(decoder.PixelWidth, decoder.PixelHeight);
            if (longest <= MaxSide && data.Length < 200_000) return new(extension, data);

            var ratio = Math.Min(1, (double)MaxSide / longest);
            var transform = new BitmapTransform
            {
                ScaledWidth = Math.Max(1, (uint)(decoder.PixelWidth * ratio)),
                ScaledHeight = Math.Max(1, (uint)(decoder.PixelHeight * ratio)),
                InterpolationMode = BitmapInterpolationMode.Fant,
            };
            // Keep PNG so transparent pictures don't turn black.
            var png = extension == "png";
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,
                png ? BitmapAlphaMode.Premultiplied : BitmapAlphaMode.Ignore, transform,
                ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
            using var output = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(png ? BitmapEncoder.PngEncoderId : BitmapEncoder.JpegEncoderId, output);
            encoder.SetSoftwareBitmap(bitmap);
            await encoder.FlushAsync();
            var result = new byte[output.Size];
            output.Seek(0);
            await output.ReadAsync(result.AsBuffer(), (uint)output.Size, InputStreamOptions.None);
            return new(png ? "png" : "jpg", result);
        }
        catch (Exception) { return new(extension, data); } // No codec for this format: Anki can still show the original.
    }
}
