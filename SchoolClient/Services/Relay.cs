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
        string json = JsonSerializer.Serialize(request, Json);
        FileRetry.Run(() =>
        {
            File.WriteAllText(tempFile, json);
            File.Move(tempFile, requestFile, overwrite: true); // HomeServer only sees the finished file
        });

        string responseFile = Path.Combine(AppPaths.OutDir, $"response_{request.Id}.json");
        DateTime giveUp = DateTime.Now + timeout;
        DateTime? unreadableSince = null;
        while (DateTime.Now < giveUp)
        {
            await Task.Delay(500, token);
            if (!File.Exists(responseFile)) continue;
            RelayResponse? response;
            try
            {
                response = JsonSerializer.Deserialize<RelayResponse>(FileRetry.Run(() => File.ReadAllText(responseFile)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                response = null; // still being written or copied by the drive sync
            }
            if (response == null)
            {
                unreadableSince ??= DateTime.Now;
                if (DateTime.Now - unreadableSince < TimeSpan.FromSeconds(20)) continue;
                return Failed(request, "The answer file is damaged: " + responseFile);
            }
            try { FileRetry.Run(() => File.Delete(responseFile)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the answer is read; leave the file */ }
            return Complete(response, request);
        }

        // Nobody picked it up: take it back, so it isn't answered later with no one waiting.
        bool withdrawn = false;
        try
        {
            if (File.Exists(requestFile)) { File.Delete(requestFile); withdrawn = true; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Failed(request, $"No answer after {timeout.TotalMinutes:0} minutes. Is HomeServer running? "
            + (withdrawn ? "The request was withdrawn; send it again." : "HomeServer had already taken the request."));
    }

    private static RelayResponse Failed(RelayRequest request, string error) =>
        new() { Id = request.Id, Model = request.Model, Status = "error", Error = error };

    // Missing or null fields in the answer are filled in, so the window never meets a null.
    private static RelayResponse Complete(RelayResponse response, RelayRequest request)
    {
        response.Id ??= request.Id;
        response.Model ??= request.Model;
        response.Status ??= "error";
        response.Text ??= "";
        if (response.Status == "done" && response.Text.Trim().Length == 0)
            return Failed(request, "The AI returned an empty answer.");
        if (response.Status != "done") response.Error ??= "HomeServer reported an error without details.";
        return response;
    }

    // Saves a pasted or dropped image as Data\in\image_<ID>.png and returns its file name.
    public static string SaveImage(BitmapSource image)
    {
        Directory.CreateDirectory(AppPaths.InDir);
        string name = $"image_{NewId()}.png";
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        string target = Path.Combine(AppPaths.InDir, name), temp = target + ".tmp";
        using (var stream = File.Create(temp)) encoder.Save(stream);
        FileRetry.Run(() => File.Move(temp, target, overwrite: true));
        return name;
    }

    public static string ImportImageFile(string path)
    {
        var decoder = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return SaveImage(decoder.Frames[0]);
    }

    public static string ImagePath(string fileName) => Path.Combine(AppPaths.InDir, fileName);
}
