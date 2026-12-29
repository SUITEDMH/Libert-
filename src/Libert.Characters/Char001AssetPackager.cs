using System.Security.Cryptography;
using System.Text.Json;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>Summary of one prepared Godot asset folder.</summary>
public sealed record Char001AssetPackageSummary(int SpriteFiles, long Bytes);

/// <summary>
/// Prepares a self-contained CHAR-001 folder for a Godot export. The manifest
/// is copied unchanged and every referenced sprite is copied with a .bin
/// suffix. The suffix keeps Godot from importing the WebP source and guarantees
/// that FileAccess can read the original bytes from the exported PCK.
/// </summary>
public static class Char001AssetPackager
{
    private const int ManifestVersion = 1;
    private const string ManifestName = "donnees.json";

    /// <summary>
    /// Validates and packages the referenced sprites. All source files are read
    /// and checked before the destination is replaced, so a refused package
    /// leaves an existing destination untouched.
    /// </summary>
    public static Result<Char001AssetPackageSummary> Prepare(
        string sourceRoot, string outputRoot)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourceRoot)
                || string.IsNullOrWhiteSpace(outputRoot))
                return Failure("char001.invalid_path",
                    "Source and destination folders are required.");

            var source = Path.GetFullPath(sourceRoot);
            var output = Path.GetFullPath(outputRoot);
            if (!Directory.Exists(source))
                return Failure("char001.invalid_path",
                    $"The CHAR-001 source folder does not exist: {source}");
            if (File.Exists(output))
                return Failure("char001.invalid_path",
                    $"The destination is a file, not a folder: {output}");
            if (IsSameOrInside(source, output) || IsSameOrInside(output, source))
                return Failure("char001.invalid_path",
                    "Source and destination folders must be distinct and not nested.");

            var manifestPath = Path.Combine(source, ManifestName);
            if (!File.Exists(manifestPath))
                return Failure("char001.invalid_manifest",
                    $"The CHAR-001 manifest is missing: {manifestPath}");

            var manifest = File.ReadAllBytes(manifestPath);
            var files = ReadFiles(source, manifest);
            WritePackage(output, manifest, files);
            return Result<Char001AssetPackageSummary>.Success(
                new Char001AssetPackageSummary(files.Count,
                    files.Sum(file => (long)file.Content.LongLength)));
        }
        catch (AssetException exception)
        {
            return Failure(exception.Code, exception.Message);
        }
        catch (JsonException exception)
        {
            return Failure("char001.invalid_manifest",
                $"The CHAR-001 manifest is not valid JSON: {exception.Message}");
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            return Failure("char001.io_error",
                $"The CHAR-001 package could not be prepared: {exception.Message}");
        }
    }

    private static IReadOnlyList<PendingFile> ReadFiles(
        string sourceRoot, byte[] manifestBytes)
    {
        using var document = JsonDocument.Parse(manifestBytes,
            new JsonDocumentOptions { AllowDuplicateProperties = false });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("version", out var version)
            || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var number)
            || number != ManifestVersion
            || !root.TryGetProperty("entries", out var entries)
            || entries.ValueKind != JsonValueKind.Object)
            throw new AssetException("char001.invalid_manifest",
                "The CHAR-001 manifest has an unsupported shape or version.");

        var files = new List<PendingFile>();
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        var bodyCount = 0;
        foreach (var body in entries.EnumerateObject())
        {
            bodyCount++;
            if (body.Value.ValueKind != JsonValueKind.Object
                || !body.Value.TryGetProperty("layers", out var layers)
                || layers.ValueKind != JsonValueKind.Object)
                throw new AssetException("char001.invalid_manifest",
                    $"Body '{body.Name}' has no valid layers object.");

            foreach (var layer in layers.EnumerateObject())
            {
                if (layer.Value.ValueKind != JsonValueKind.Object
                    || !layer.Value.TryGetProperty("file", out var fileElement)
                    || fileElement.ValueKind != JsonValueKind.String)
                    throw new AssetException("char001.invalid_manifest",
                        $"Layer '{body.Name}/{layer.Name}' has no file path.");
                if (!Char001AssetPath.TryNormalize(fileElement.GetString(),
                        out var relativePath))
                    throw new AssetException("char001.unsafe_path",
                        $"Layer '{body.Name}/{layer.Name}' has an unsafe path.");
                if (!seenPaths.Add(relativePath))
                    throw new AssetException("char001.invalid_manifest",
                        $"The path '{relativePath}' is declared more than once.");
                if (!layer.Value.TryGetProperty("bytes", out var bytesElement)
                    || bytesElement.ValueKind != JsonValueKind.Number
                    || !bytesElement.TryGetInt64(out var expectedBytes)
                    || expectedBytes <= 0
                    || !layer.Value.TryGetProperty("sha256", out var hashElement)
                    || hashElement.ValueKind != JsonValueKind.String
                    || !IsSha256(hashElement.GetString()))
                    throw new AssetException("char001.invalid_manifest",
                        $"Layer '{body.Name}/{layer.Name}' has invalid integrity metadata.");

                var sourcePath = Path.Combine(sourceRoot, PlatformPath(relativePath));
                if (!IsSameOrInside(sourceRoot, sourcePath)
                    || ContainsSymbolicLink(sourceRoot, relativePath))
                    throw new AssetException("char001.unsafe_path",
                        $"Layer '{body.Name}/{layer.Name}' escapes the source folder.");
                if (!File.Exists(sourcePath))
                    throw new AssetException("char001.missing_sprite",
                        $"The sprite is missing: {relativePath}");

                var content = File.ReadAllBytes(sourcePath);
                var actualHash = Convert.ToHexString(SHA256.HashData(content));
                if (content.LongLength != expectedBytes
                    || !string.Equals(actualHash, hashElement.GetString(),
                        StringComparison.OrdinalIgnoreCase))
                    throw new AssetException("char001.integrity_mismatch",
                        $"The sprite does not match its manifest: {relativePath}");
                if (!IsWebp(content))
                    throw new AssetException("char001.invalid_sprite",
                        $"The sprite is not a WebP file: {relativePath}");

                files.Add(new PendingFile(relativePath, content));
            }
        }

        if (bodyCount == 0 || files.Count == 0)
            throw new AssetException("char001.invalid_manifest",
                "The CHAR-001 manifest must declare at least one sprite.");
        return files;
    }

    private static void WritePackage(
        string outputRoot, byte[] manifest, IReadOnlyList<PendingFile> files)
    {
        var parent = Directory.GetParent(outputRoot)?.FullName
            ?? throw new AssetException("char001.invalid_path",
                "The destination has no parent folder.");
        Directory.CreateDirectory(parent);
        var temporary = Path.Combine(parent,
            $".{Path.GetFileName(outputRoot)}.tmp-{Guid.NewGuid():N}");
        var backup = Path.Combine(parent,
            $".{Path.GetFileName(outputRoot)}.backup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporary);
        var movedOld = false;
        var installed = false;
        try
        {
            File.WriteAllBytes(Path.Combine(temporary, ManifestName), manifest);
            foreach (var file in files)
            {
                var target = Path.Combine(temporary,
                    PlatformPath(file.RelativePath + ".bin"));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, file.Content);
                var copied = File.ReadAllBytes(target);
                if (!copied.AsSpan().SequenceEqual(file.Content))
                    throw new AssetException("char001.integrity_mismatch",
                        $"The copied sprite differs from its source: {file.RelativePath}");
            }

            var copiedManifest = Path.Combine(temporary, ManifestName);
            if (!File.ReadAllBytes(copiedManifest).AsSpan().SequenceEqual(manifest))
                throw new AssetException("char001.integrity_mismatch",
                    "The copied manifest differs from its source.");

            if (Directory.Exists(outputRoot))
            {
                Directory.Move(outputRoot, backup);
                movedOld = true;
            }
            Directory.Move(temporary, outputRoot);
            installed = true;
            if (movedOld)
                Directory.Delete(backup, recursive: true);
        }
        catch
        {
            if (installed && Directory.Exists(outputRoot))
                Directory.Delete(outputRoot, recursive: true);
            if (movedOld && Directory.Exists(backup)
                && !Directory.Exists(outputRoot))
                Directory.Move(backup, outputRoot);
            throw;
        }
        finally
        {
            if (Directory.Exists(temporary))
                Directory.Delete(temporary, recursive: true);
        }
    }

    private static string PlatformPath(string relative)
        => relative.Replace('/', Path.DirectorySeparatorChar);

    private static bool ContainsSymbolicLink(string sourceRoot, string relativePath)
    {
        var current = sourceRoot;
        foreach (var segment in PlatformPath(relativePath)
            .Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            if (!File.Exists(current) && !Directory.Exists(current))
                continue;
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                return true;
        }
        return false;
    }

    private static bool IsSameOrInside(string root, string candidate)
    {
        var relative = Path.GetRelativePath(root, candidate);
        return relative == "."
            || (!Path.IsPathRooted(relative)
                && relative != ".."
                && !relative.StartsWith(".." + Path.DirectorySeparatorChar,
                    StringComparison.Ordinal));
    }

    private static bool IsSha256(string? value)
        => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static bool IsWebp(byte[] content)
        => content.Length >= 12
            && content[0] == (byte)'R' && content[1] == (byte)'I'
            && content[2] == (byte)'F' && content[3] == (byte)'F'
            && content[8] == (byte)'W' && content[9] == (byte)'E'
            && content[10] == (byte)'B' && content[11] == (byte)'P';

    private static Result<Char001AssetPackageSummary> Failure(
        string code, string message)
        => Result<Char001AssetPackageSummary>.Failure(new Error(
            code, message, ErrorSeverity.Error));

    private sealed record PendingFile(string RelativePath, byte[] Content);

    private sealed class AssetException : Exception
    {
        public AssetException(string code, string message)
            : base(message)
            => Code = code;

        public string Code { get; }
    }
}
