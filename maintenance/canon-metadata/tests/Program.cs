using FrameVault;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Exif.Makernotes;

var passed = 0;
void Check(bool condition, string message) { if (!condition) throw new Exception(message); passed++; Console.WriteLine("PASS " + message); }
var source = new PhotoCandidate("sample.JPG", new DateTime(2026, 1, 2, 3, 4, 5));
var camera = new ExifIfd0Directory(); camera.Set(0x010f, "Canon"); camera.Set(0x0110, "Canon EOS 200D");
var exif = new ExifSubIfdDirectory(); exif.Set(0xa431, "TEST-BODY"); exif.Set(0xa435, "LENS-ONLY"); exif.Set(0xa434, "18-200mm");
var canon = new CanonMakernoteDirectory(); canon.Set(0x0007, "Firmware Version 1.0.1");
var extra = ExifToolMetadata.Parse("""[{"Composite:LensID":"Sigma 18-200mm f/3.5-6.3 DC OS HSM [II]","Canon:FileNumber":1088718,"Canon:ImageCount":12345}]""");
var result = CameraMetadataReader.FromDirectories([camera, exif, canon], source, extra);
Check(result.CameraModel == "Canon EOS 200D", "standard Canon model precedes numeric model IDs");
Check(result.CameraMake == "Canon", "camera make is independent of lens make");
Check(result.SerialNumber == "TEST-BODY", "body serial is not replaced with lens serial");
Check(result.FirmwareVersion == "1.0.1", "Canon firmware prefix is cleaned");
Check(result.LensModel == "18-200mm", "direct lens model remains distinct from inferred identity");
Check(result.LensMake.StartsWith("Sigma") && result.LensMake.Contains("추정"), "third-party lens make is labelled as inferred");
Check(result.LensIdentification.Contains("Sigma 18-200mm"), "contextual lens ID is displayed separately");
Check(result.ShutterCount == "사진에서 확인 불가", "file number and image count cannot become shutter count");
Check(result.BodyManufactureDate == "사진에 기록되지 않음", "manufacture date is not guessed from serial or capture date");
var ambiguous = ExifToolMetadata.Parse("""[{"Composite:LensID":"Canon or Sigma or Tamron Lens"}]""");
var ambiguousResult = CameraMetadataReader.FromDirectories([camera, exif], source, ambiguous);
Check(ambiguousResult.LensIdentification == "" && ambiguousResult.LensMake == "사진에 기록되지 않음", "ambiguous lens identity is not presented as a manufacturer");
var noBody = new ExifSubIfdDirectory(); noBody.Set(0xa435, "LENS-ONLY");
Check(CameraMetadataReader.FromDirectories([camera, noBody], source).SerialNumber == "사진에 기록되지 않음", "lens-only serial cannot leak into body field");
var nikon = new NikonType2MakernoteDirectory(); nikon.Set(0x00a7, (uint)54321);
Check(CameraMetadataReader.FromDirectories([nikon], source).ShutterCount == "54321", "Nikon A7 shutter counter regression");
Check(ExifToolMetadata.Parse("""[{"Canon:ShutterCount":45678}]""").ShutterCount() == "45678", "explicit Canon counter accepted");
Check(ExifToolMetadata.Parse("""[{"Canon:ShutterCount":"-1"}]""").ShutterCount() == "", "negative counter rejected");
Check(ExifToolMetadata.Parse("""[{"Canon:ShutterCount":"1.5"}]""").ShutterCount() == "", "fractional counter rejected");
var zeroSerial = new ExifSubIfdDirectory(); zeroSerial.Set(0xa431, "0000000000");
Check(CameraMetadataReader.FromDirectories([camera, zeroSerial], source).SerialNumber == "사진에 기록되지 않음", "all-zero body serial is treated as missing");
var externalDate = ExifToolMetadata.Parse("""[{"ExifIFD:DateTimeOriginal":"2026:11:02 13:14:15"}]""");
Check(CameraMetadataReader.FromDirectories([], source, externalDate).CaptureDate == "2026-11-02 13:14:15", "external EXIF date precedes filesystem fallback");
using (var invalid = new MemoryStream([0, 1, 2, 3]))
    Check(CameraMetadataReader.Read(invalid, source).MetadataNote.Length > 0, "corrupt metadata gives an explanation without crashing");
foreach (var file in args)
{
    using var stream = File.OpenRead(file);
    var metadata = CameraMetadataReader.Read(stream, new PhotoCandidate(Path.GetFullPath(file), File.GetLastWriteTime(file)));
    Check(metadata.CameraModel == "Canon EOS 200D", Path.GetExtension(file) + " real card camera model");
    Check(metadata.FirmwareVersion == "1.0.1", Path.GetExtension(file) + " real card firmware");
    Check(metadata.SerialNumber != "사진에 기록되지 않음", Path.GetExtension(file) + " real card body serial present (not printed)");
    Check(metadata.LensIdentification.Contains("Sigma 18-200mm"), Path.GetExtension(file) + " real card contextual lens identity");
    Check(metadata.ShutterCount == "사진에서 확인 불가", Path.GetExtension(file) + " real card has no authoritative counter");
}
if (args.Length > 0)
{
    var before = Directory.GetFiles(Path.GetTempPath(), "FrameVault-metadata-*").ToHashSet();
    using (var stream = File.OpenRead(args[0]))
    {
        var staged = CameraMetadataReader.Read(stream, source);
        Check(staged.CameraModel == "Canon EOS 200D" && staged.LensIdentification.Contains("Sigma"), "WPD-like stream without a local pathname is staged and analysed");
    }
    Check(Directory.GetFiles(Path.GetTempPath(), "FrameVault-metadata-*").All(before.Contains), "metadata staging is removed after success");
    using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
    try { using var stream = File.OpenRead(args[0]); _ = CameraMetadataReader.Read(stream, source, cancelled.Token); throw new Exception("Cancellation ignored"); }
    catch (OperationCanceledException) { Check(true, "metadata staging honours cancellation"); }
    Check(Directory.GetFiles(Path.GetTempPath(), "FrameVault-metadata-*").All(before.Contains), "metadata staging is removed after cancellation");
    var helper = ExifToolMetadataReader.ToolPath;
    var disabled = helper + ".disabled-for-test";
    File.Move(helper, disabled);
    try
    {
        using var stream = File.OpenRead(args[0]);
        var fallback = CameraMetadataReader.Read(stream, new PhotoCandidate(Path.GetFullPath(args[0]), DateTime.Now));
        Check(fallback.CameraModel == "Canon EOS 200D" && fallback.FirmwareVersion == "1.0.1", "missing helper retains basic Canon EXIF");
        Check(fallback.MetadataNote.Length > 0, "missing helper is explained");
    }
    finally { File.Move(disabled, helper); }
}
Console.WriteLine($"Passed {passed} assertions.");

namespace FrameVault { public sealed record PhotoCandidate(string FullPath, DateTime TakenAt) { public string FileName => Path.GetFileName(FullPath); } }
