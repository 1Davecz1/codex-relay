using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace RelayClient.Services;

// Talks to HomeServer through files: writes Data\in\request_<ID>.json, reads the answer as it grows in
// Data\out\response_<ID>.stream and takes the finished one from Data\out\response_<ID>.json.
// With a key (see RelayCrypto) all three, and pictures, are encrypted.
public static class Relay
{
    private static readonly JsonSerializerOptions Json = new();

    public static string NewId() => $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid().ToString("N")[..6]}";

    private static string LocalImageDir => Path.Combine(AppPaths.LocalDir, "images");

    // onText receives each new piece of the answer while it is being written (on the caller's thread).
    public static async Task<RelayResponse> SendAsync(RelayRequest request, TimeSpan timeout, CancellationToken token,
        Action<string>? onText = null)
    {
        string requestFile = Path.Combine(AppPaths.InDir, $"request_{request.Id}.json");
        string? problem = await Task.Run(() => RelayCrypto.Mismatch(new StatusReader().ReadHeartbeat()), token);
        if (problem != null) return Failed(request, problem, "Encryption");

        await Task.Run(() => Write(request, requestFile), token);

        string responseFile = Path.Combine(AppPaths.OutDir, $"response_{request.Id}.json");
        var stream = new StreamTail(Path.Combine(AppPaths.OutDir, $"response_{request.Id}.stream"), request.Id);
        DateTime giveUp = DateTime.Now + timeout;
        DateTime? unreadableSince = null;
        while (DateTime.Now < giveUp)
        {
            await Task.Delay(200, token);
            if (onText != null)
            {
                string added = await Task.Run(stream.ReadNew, token);
                if (added.Length > 0) onText(added);
            }

            if (!await Task.Run(() => File.Exists(responseFile), token)) continue;
            var (response, reason) = await Task.Run(() => ReadResponse(responseFile, request.Id), token);
            if (response == null)
            {
                unreadableSince ??= DateTime.Now;
                if (DateTime.Now - unreadableSince < TimeSpan.FromSeconds(reason == null ? 20 : 5)) continue;
                return Failed(request, (reason ?? "The answer file is damaged:") + " " + responseFile);
            }
            TryDelete(responseFile);
            TryDelete(stream.FilePath);
            return Complete(response, request);
        }

        // Nobody picked it up: take it back, so it isn't answered later with no one waiting.
        bool withdrawn = File.Exists(requestFile) && TryDelete(requestFile);
        return Failed(request, $"No answer after {timeout.TotalMinutes:0} minutes. Is HomeServer running? "
            + (withdrawn ? "The request was withdrawn; send it again." : "HomeServer had already taken the request."));
    }

    private static void Write(RelayRequest request, string requestFile)
    {
        Directory.CreateDirectory(AppPaths.InDir);
        if (RelayCrypto.Enabled) SendPictures(request);
        long embedded = 0;
        foreach (string name in request.Images.Distinct())
        {
            if (!IsRelayImage(name)) continue;
            string file = ImagePath(name);
            if (!File.Exists(file)) continue;
            long size = new FileInfo(file).Length;
            if (size > 4 * 1024 * 1024 || embedded + size > 12 * 1024 * 1024) continue;
            byte[] data = FileRetry.Run(() => File.ReadAllBytes(file));
            if (data.Length > 4 * 1024 * 1024 || embedded + data.Length > 12 * 1024 * 1024) continue;
            request.ImageData[name] = Convert.ToBase64String(data);
            embedded += data.Length;
        }
        request.Created = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string json = JsonSerializer.Serialize(request, Json);
        if (RelayCrypto.Enabled) json = RelayCrypto.Seal(json, "req:" + request.Id);
        string tempFile = requestFile + ".tmp";
        FileRetry.Run(() =>
        {
            File.WriteAllText(tempFile, json);
            File.Move(tempFile, requestFile, overwrite: true); // HomeServer only sees the finished file
        });
    }

    // Encrypted copies of the pictures the request refers to: Data\in\<name>.enc
    private static void SendPictures(RelayRequest request)
    {
        foreach (string name in request.Images.Concat(request.Messages.SelectMany(m => m.Images)).Distinct())
        {
            if (!IsRelayImage(name)) continue;
            string source = ImagePath(name), target = Path.Combine(AppPaths.InDir, name + ".enc");
            if (!File.Exists(source)) continue;
            byte[] data = RelayCrypto.SealBytes(FileRetry.Run(() => File.ReadAllBytes(source)), "img:" + name);
            FileRetry.Run(() =>
            {
                File.WriteAllBytes(target + ".tmp", data);
                File.Move(target + ".tmp", target, overwrite: true);
            });
        }
    }

    // (null, null) = not readable yet. (null, reason) = readable but not acceptable.
    private static (RelayResponse?, string?) ReadResponse(string file, string id)
    {
        try
        {
            string text = FileRetry.Run(() => File.ReadAllText(file)).Trim();
            if (RelayCrypto.Enabled)
            {
                if (!text.StartsWith(RelayCrypto.Magic + "."))
                    return (null, "The answer was not encrypted and was rejected:");
                try { text = RelayCrypto.Open(text, "res:" + id); }
                catch (CryptographicException) { return (null, "The answer could not be decrypted and was rejected:"); }
            }
            var response = JsonSerializer.Deserialize<RelayResponse>(text);
            if (response != null && response.Id != id)
                return (null, "The answer belongs to another request and was rejected:");
            return (response, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return (null, null); // still being written or copied by the drive sync
        }
    }

    // Reads the lines HomeServer has added to the .stream file since the last look.
    private sealed class StreamTail(string file, string id)
    {
        private long _position;
        private int _next;
        private bool _broken; // a bad line: stop showing it live, the final answer still arrives

        public string FilePath => file;

        public string ReadNew()
        {
            var added = new StringBuilder();
            if (_broken) return "";
            try
            {
                if (!File.Exists(file)) return "";
                using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (input.Length <= _position) return "";
                input.Position = _position;
                var buffer = new byte[Math.Min(input.Length - _position, 4_000_000)];
                int read = input.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
                if (read == 0) return "";
                int complete = Array.LastIndexOf(buffer, (byte)'\n', read - 1, read) + 1; // whole lines only
                if (complete == 0) return "";
                foreach (string line in Encoding.UTF8.GetString(buffer, 0, complete).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string json = RelayCrypto.Enabled ? RelayCrypto.Open(line, $"stm:{id}:{_next}") : line;
                    using var piece = JsonDocument.Parse(json);
                    if (piece.RootElement.GetProperty("seq").GetInt32() != _next) throw new JsonException("out of order");
                    added.Append(piece.RootElement.GetProperty("text").GetString());
                    _next++;
                }
                _position += complete;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // busy right now: read again from the same place
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            {
                _broken = true;
            }
            return added.ToString();
        }
    }

    private static bool TryDelete(string file)
    {
        try { FileRetry.Run(() => File.Delete(file)); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static RelayResponse Failed(RelayRequest request, string error, string? status = null) =>
        new() { Id = request.Id, Model = request.Provider, Status = "error", Error = error, EngineStatus = status };

    // Missing or null fields in the answer are filled in, so the window never meets a null.
    private static RelayResponse Complete(RelayResponse response, RelayRequest request)
    {
        response.Id ??= request.Id;
        response.Model ??= request.Provider;
        response.Status ??= "error";
        response.Text ??= "";
        if (response.Status == "done" && response.Images is { Count: > 0 })
            StoreReplyImages(response, request.Id);
        if (response.Status == "done" && response.Text.Trim().Length == 0 && response.SavedImages.Count == 0)
            return Failed(request, "The AI returned an empty answer.");
        if (response.Status != "done") response.Error ??= "HomeServer reported an error without details.";
        return response;
    }

    private static void StoreReplyImages(RelayResponse response, string id)
    {
        int bytesSaved = 0;
        int skipped = Math.Max(0, response.Images!.Count - 4);
        foreach (var image in response.Images.Take(4))
        {
            try
            {
                if (image?.Type is not ("png" or "jpg" or "webp") ||
                    string.IsNullOrEmpty(image.Data) || image.Data.Length > 6990510)
                { skipped++; continue; }
                byte[] data = Convert.FromBase64String(image.Data);
                bool correctType = image.Type switch
                {
                    "png" => data.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
                    "jpg" => data.AsSpan().StartsWith(new byte[] { 255, 216, 255 }),
                    _ => data.Length >= 12 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                        data.AsSpan(8, 4).SequenceEqual("WEBP"u8)
                };
                if (!correctType || data.Length > 5 * 1024 * 1024 || bytesSaved + data.Length > 12 * 1024 * 1024)
                { skipped++; continue; }

                Directory.CreateDirectory(LocalImageDir);
                string name = $"reply_{id}_{response.SavedImages.Count + 1}.{image.Type}";
                File.WriteAllBytes(Path.Combine(LocalImageDir, name), data);
                response.SavedImages.Add(name);
                bytesSaved += data.Length;
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            { skipped++; }
        }
        if (skipped > 0)
            response.Text = (response.Text + "\n\nSome generated images could not be saved on this PC.").Trim();
    }

    // Saves a pasted or dropped image as image_<ID>.png and returns its file name. Without encryption it
    // goes straight to Data\in; with it, it stays on this PC and only an encrypted copy is sent.
    public static string SaveImage(BitmapSource image)
    {
        string folder = RelayCrypto.Enabled ? LocalImageDir : AppPaths.InDir;
        Directory.CreateDirectory(folder);
        string name = $"image_{NewId()}.png";
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        string target = Path.Combine(folder, name), temp = target + ".tmp";
        using (var stream = File.Create(temp)) encoder.Save(stream);
        FileRetry.Run(() => File.Move(temp, target, overwrite: true));
        return name;
    }

    public static string ImportImageFile(string path)
    {
        if (Path.GetExtension(path).Equals(".webp", StringComparison.OrdinalIgnoreCase))
        {
            string folder = RelayCrypto.Enabled ? LocalImageDir : AppPaths.InDir;
            Directory.CreateDirectory(folder);
            string name = $"image_{NewId()}.webp";
            string target = Path.Combine(folder, name);
            string temporary = target + ".tmp";
            try
            {
                using (var source = File.OpenRead(path))
                {
                    Span<byte> header = stackalloc byte[12];
                    source.ReadExactly(header);
                    if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("WEBP"u8))
                        throw new InvalidDataException("The file does not contain a WebP image.");
                    source.Position = 0;
                    using var output = File.Create(temporary);
                    source.CopyTo(output);
                }
                FileRetry.Run(() => File.Move(temporary, target));
                return name;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        var decoder = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return SaveImage(decoder.Frames[0]);
    }

    private static bool IsRelayImage(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name, @"\Aimage_[A-Za-z0-9_-]{1,80}\.(png|webp)\z");

    public static string ImagePath(string fileName)
    {
        string local = Path.Combine(LocalImageDir, fileName);
        return File.Exists(local) ? local : Path.Combine(AppPaths.InDir, fileName);
    }
}
