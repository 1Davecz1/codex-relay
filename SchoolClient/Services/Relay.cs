using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace SchoolClient.Services;

// Talks to HomeServer through files: writes Data\in\request_<ID>.json and waits for Data\out\response_<ID>.json.
public static class Relay
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string NewId() => $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid().ToString("N")[..6]}";

    public static async Task<RelayResponse> SendAsync(RelayRequest request, TimeSpan timeout, CancellationToken token)
    {
        Directory.CreateDirectory(AppPaths.InDir);
        string requestFile = Path.Combine(AppPaths.InDir, $"request_{request.Id}.json");
        string tempFile = requestFile + ".tmp";
        await File.WriteAllTextAsync(tempFile, JsonSerializer.Serialize(request, Json), token);
        File.Move(tempFile, requestFile, overwrite: true); // HomeServer only sees the finished file

        string responseFile = Path.Combine(AppPaths.OutDir, $"response_{request.Id}.json");
        DateTime giveUp = DateTime.Now + timeout;
        while (DateTime.Now < giveUp)
        {
            await Task.Delay(500, token);
            if (!File.Exists(responseFile)) continue;
            try
            {
                string text = await File.ReadAllTextAsync(responseFile, token);
                var response = JsonSerializer.Deserialize<RelayResponse>(text);
                File.Delete(responseFile);
                if (response != null) return response;
            }
            catch (IOException)
            {
                // Still being written or copied by the drive sync: try again on the next loop.
            }
        }
        return new RelayResponse
        {
            Id = request.Id,
            Model = request.Model,
            Status = "error",
            Error = $"No answer after {timeout.TotalMinutes:0} minutes. Is HomeServer running? The request is still waiting in Data\\in.",
        };
    }

    // Saves a pasted or dropped image as Data\in\image_<ID>.png and returns its file name.
    public static string SaveImage(BitmapSource image)
    {
        Directory.CreateDirectory(AppPaths.InDir);
        string name = $"image_{NewId()}.png";
        using var stream = File.Create(Path.Combine(AppPaths.InDir, name));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(stream);
        return name;
    }

    public static string ImportImageFile(string path)
    {
        var decoder = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return SaveImage(decoder.Frames[0]);
    }

    public static string ImagePath(string fileName) => Path.Combine(AppPaths.InDir, fileName);
}
