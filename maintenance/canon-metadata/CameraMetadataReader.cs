using System.Globalization;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Exif.Makernotes;
using ImageMetadataReader = MetadataExtractor.ImageMetadataReader;

namespace FrameVault;

public sealed record CameraMetadataSummary(
    string FileName, string CaptureDate, string ShutterCount, string CameraModel,
    string SerialNumber, string BodyManufactureDate, string LensMake, string LensModel, string LensInfo,
    string CameraMake = "", string FirmwareVersion = "", string LensIdentification = "",
    string CounterNote = "", string MetadataNote = "");

public static class CameraMetadataReader
{
    private const string Missing = "사진에 기록되지 않음";

    public static CameraMetadataSummary Read(Stream stream, PhotoCandidate source, CancellationToken ct = default)
    {
        string? staged = null;
        Stream input = stream;
        try
        {
            // WPD streams may not have a local pathname. Stage only for the read-only helper.
            var path = Path.IsPathFullyQualified(source.FullPath) && File.Exists(source.FullPath) ? source.FullPath : null;
            if (path is null && ExifToolMetadataReader.Available)
            {
                staged = Path.Combine(Path.GetTempPath(), "FrameVault-metadata-" + Guid.NewGuid().ToString("N") + Path.GetExtension(source.FileName));
                using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[1_048_576];
                    long total = 0;
                    int read;
                    while ((read = stream.Read(buffer)) != 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        total += read;
                        if (total > 512L * 1_048_576) throw new IOException("카메라 정보용 임시 파일 한도(512MB)를 초과했습니다.");
                        output.Write(buffer, 0, read);
                    }
                }
                input = File.OpenRead(staged);
                path = staged;
            }
            ct.ThrowIfCancellationRequested();
            IReadOnlyList<MetadataExtractor.Directory> directories;
            var note = "";
            try { directories = ImageMetadataReader.ReadMetadata(input); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                directories = Array.Empty<MetadataExtractor.Directory>();
                note = "기본 EXIF를 읽지 못했습니다. 파일 형식 또는 메타데이터 손상 여부를 확인하세요.";
            }
            var extra = path is not null ? ExifToolMetadataReader.Read(path, ct) : new ExifToolMetadata(new Dictionary<string, string>());
            if (extra.Values.Count > 0) note = "";
            return FromDirectories(directories, source, extra, note);
        }
        finally
        {
            if (!ReferenceEquals(input, stream)) input.Dispose();
            if (staged is not null) { try { File.Delete(staged); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
    }

    public static CameraMetadataSummary FromDirectories(IReadOnlyList<MetadataExtractor.Directory> directories,
        PhotoCandidate source, ExifToolMetadata? extra = null, string note = "")
    {
        extra ??= new(new Dictionary<string, string>());
        var ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        var exif = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        var canon = directories.OfType<CanonMakernoteDirectory>().FirstOrDefault();
        // Exact standard tag IDs precede manufacturer-specific fallbacks.
        var make = First(Value(ifd0, 0x010f), extra.Get("IFD0:Make"));
        var model = First(Value(ifd0, 0x0110), extra.Get("IFD0:Model", "Canon:Model"));
        var serial = First(ValidSerial(Value(exif, 0xa431)), ValidSerial(extra.Get("ExifIFD:SerialNumber", "ExifIFD:BodySerialNumber", "Canon:SerialNumber", "Nikon:SerialNumber")), ValidSerial(Exact(directories, ["Body Serial Number", "Camera Serial Number", "Serial Number"], excludeLens: true)));
        var manufacture = First(Exact(directories, ["Camera Manufacture Date", "Body Manufacture Date", "Manufacturing Date", "Manufacture Date", "Production Date"], excludeLens: true), extra.Get("Canon:ManufactureDate", "Canon:ManufacturingDate", "Canon:CameraManufactureDate"));
        var firmware = First(Value(canon, 0x0007), extra.Get("Canon:CanonFirmwareVersion", "Canon:FirmwareVersion", "Nikon:FirmwareVersion"), Exact(directories, ["Firmware Version"]));
        if (firmware.StartsWith("Firmware Version ", StringComparison.OrdinalIgnoreCase)) firmware = firmware[17..].Trim();
        var lensModel = First(Value(exif, 0xa434), extra.Get("ExifIFD:LensModel", "Canon:LensModel"), Value(canon, 0x0095));
        var lensInfo = First(Value(exif, 0xa432), extra.Get("ExifIFD:LensSpecification", "ExifIFD:LensInfo", "Canon:LensSpec"));
        var identification = extra.Get("Composite:LensID");
        if (identification.Contains(" or ", StringComparison.OrdinalIgnoreCase) || identification.StartsWith("Unknown", StringComparison.OrdinalIgnoreCase)) identification = "";
        if (identification == lensModel) identification = "";
        var lensMake = First(Value(exif, 0xa433), extra.Get("ExifIFD:LensMake"));
        if (lensMake.Length == 0 && identification.Length > 0)
        {
            foreach (var brand in new[] { "Sigma", "Tamron", "Canon", "Nikon", "Sony", "Tokina", "Zeiss", "Samyang", "Voigtlander" })
                if (identification.StartsWith(brand + " ", StringComparison.OrdinalIgnoreCase)) { lensMake = brand + " (식별 결과 기반 추정)"; break; }
        }
        var count = First(ReadExplicitCount(directories), extra.ShutterCount());
        var counterNote = count.Length > 0
            ? "사진 촬영 시점의 제조사 카운터입니다. 기계식 셔터만의 누적 작동 수와는 다를 수 있습니다."
            : "이 사진에서 읽을 수 있는 셔터 카운터가 없습니다. 파일 번호·사진 수를 누적 셔터 수로 대신하지 않습니다.";
        DateTime date = default;
        var hasExifDate = exif is not null && MetadataExtractor.DirectoryExtensions.TryGetDateTime(exif, 0x9003, out date);
        if (!hasExifDate) hasExifDate = DateTime.TryParseExact(extra.Get("ExifIFD:DateTimeOriginal"), ["yyyy:MM:dd HH:mm:ss", "yyyy:MM:dd HH:mm:ss.FFFFFFF"], CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        var captured = hasExifDate ? date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : source.TakenAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " (파일 날짜)";
        var diagnostics = string.Join("\n", new[] { note, extra.Diagnostic }.Where(x => x.Length > 0));
        return new(source.FileName, captured, count.Length > 0 ? count : "사진에서 확인 불가", Display(model), Display(serial), Display(manufacture), Display(lensMake), Display(lensModel), Display(lensInfo), Display(make), Display(firmware), identification, counterNote, diagnostics);
    }

    private static string ReadExplicitCount(IReadOnlyList<MetadataExtractor.Directory> directories)
    {
        foreach (var directory in directories.OfType<NikonType2MakernoteDirectory>())
            if (Unsigned(directory.GetObject(0x00a7)) is { Length: > 0 } count) return count;
        foreach (var directory in directories)
        foreach (var tag in directory.Tags)
            if (new[] { "Shutter Count", "Shutter Releases", "Total Shutter Releases", "Actuation Count" }.Contains(tag.Name, StringComparer.OrdinalIgnoreCase))
            {
                var count = Unsigned(directory.GetObject(tag.Type));
                if (count.Length > 0) return count;
            }
        return "";
    }

    private static string Unsigned(object? value) => ulong.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count.ToString(CultureInfo.InvariantCulture) : "";
    private static string Value(MetadataExtractor.Directory? directory, int tag)
    {
        try { return Clean(directory?.GetDescription(tag)); } catch { return ""; }
    }
    private static string Exact(IReadOnlyList<MetadataExtractor.Directory> directories, string[] names, bool excludeLens = false)
    {
        foreach (var name in names)
        foreach (var directory in directories)
        foreach (var tag in directory.Tags)
            if (string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase) &&
                (!excludeLens || (!tag.Name.Contains("Lens", StringComparison.OrdinalIgnoreCase) && !directory.Name.Contains("Lens", StringComparison.OrdinalIgnoreCase))))
            {
                var value = Value(directory, tag.Type);
                if (value.Length > 0) return value;
            }
        return "";
    }
    private static string ValidSerial(string value) => value.Length > 0 && value.Any(c => c != '0' && !char.IsWhiteSpace(c)) ? value : "";
    private static string First(params string[] values) => values.FirstOrDefault(value => value.Length > 0) ?? "";
    private static string Display(string value) => value.Length > 0 ? value : Missing;
    private static string Clean(string? value) => string.IsNullOrWhiteSpace(value) ? "" : value.Trim().Replace("\0", "");
}
