using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FrameVault;

public sealed record ExifToolMetadata(IReadOnlyDictionary<string, string> Values, string Diagnostic = "")
{
    public string Get(params string[] keys)
    {
        foreach (var key in keys)
            if (Values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) return value.Trim();
        return "";
    }

    public static ExifToolMetadata Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() != 1)
            throw new InvalidDataException("Expected one metadata result.");
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in document.RootElement[0].EnumerateObject())
            if (item.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                result[item.Name] = item.Value.ToString().Trim().Replace("\0", "");
        return new(result);
    }

    public string ShutterCount()
    {
        // Never promote ImageCount, FileNumber, ImageNumber, or FileIndex to a shutter count.
        foreach (var key in new[] { "Canon:ShutterCount", "Nikon:ShutterCount", "Sony:ShutterCount", "Pentax:ShutterCount", "Olympus:ShutterCount", "MakerNotes:ShutterCount" })
        {
            var value = Get(key);
            if (ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count))
                return count.ToString(CultureInfo.InvariantCulture);
        }
        return "";
    }
}

public static class ExifToolMetadataReader
{
    public static string ToolPath => Path.Combine(AppContext.BaseDirectory, "tools", "exiftool", "exiftool.exe");
    public static bool Available => File.Exists(ToolPath);

    public static ExifToolMetadata Read(string file, CancellationToken ct)
    {
        if (!Available) return new(new Dictionary<string, string>(), "추가 메타데이터 도구가 없어 기본 EXIF로 표시합니다.");
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo(ToolPath)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, StandardInputEncoding = new UTF8Encoding(false),
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        // All arguments are read-only. Disable user-supplied Perl configs and shell interpretation.
        foreach (var argument in new[] { "-config", "", "-j", "-G1", "-a", "-s", "-charset", "filename=UTF8",
            "-Make", "-Model", "-DateTimeOriginal", "-SerialNumber", "-BodySerialNumber", "-FirmwareVersion", "-CanonFirmwareVersion",
            "-ShutterCount", "-LensMake", "-LensModel", "-LensID", "-LensType", "-LensInfo", "-LensSpec", "-LensSpecification",
            "-ManufactureDate", "-ManufacturingDate", "-CameraManufactureDate", "-@", "-" })
            process.StartInfo.ArgumentList.Add(argument);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            ct.ThrowIfCancellationRequested();
            var fullPath = Path.GetFullPath(file);
            if (fullPath.IndexOfAny(['\r', '\n']) >= 0) throw new InvalidDataException("Invalid filename.");
            process.Start();
            // ExifTool's Windows argv can use the ANSI code page. UTF-8 stdin preserves Korean paths.
            process.StandardInput.WriteLine("--");
            process.StandardInput.WriteLine(fullPath);
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
            var json = output.GetAwaiter().GetResult();
            _ = errors.GetAwaiter().GetResult();
            if (process.ExitCode != 0 || json.Length > 262_144)
                return new(new Dictionary<string, string>(), "추가 메타데이터 분석이 완료되지 않아 기본 EXIF로 표시합니다.");
            return ExifToolMetadata.Parse(json);
        }
        catch (OperationCanceledException)
        {
            Stop(process);
            ct.ThrowIfCancellationRequested();
            return new(new Dictionary<string, string>(), "추가 메타데이터 분석 시간이 초과되어 기본 EXIF로 표시합니다.");
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or JsonException or InvalidOperationException)
        {
            Stop(process);
            return new(new Dictionary<string, string>(), "추가 메타데이터를 읽지 못해 기본 EXIF로 표시합니다.");
        }
    }

    private static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
