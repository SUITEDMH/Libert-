using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Libert.Characters.Tests;

/// <summary>
/// Guards the CHAR-001 sprites that ship with the repository against their
/// manifest. A clone must be able to launch the Godot host without running
/// tools/extract_char001.py, so the images are committed and the manifest
/// stays the authority on what they must contain: a regenerated set that was
/// never committed, a truncated file or a hand-edited image all fail here
/// before anyone sees a broken character on screen.
/// </summary>
public sealed class Char001AssetsTests
{
    private const string RelativeManifest =
        "assets/characters/CHAR-001/donnees.json";

    private const int ManifestVersion = 1;
    private const int ExpectedBodies = 26;
    private const int ExpectedLayers = 768;

    [Fact]
    public void EverySpriteOfTheManifestIsCommittedAndUnchanged()
    {
        var manifest = RepositoryFile(RelativeManifest);
        Assert.True(File.Exists(manifest), $"manifeste introuvable : {manifest}");
        var assetFolder = Path.GetDirectoryName(manifest)!;

        using var document = JsonDocument.Parse(File.ReadAllText(manifest));
        var root = document.RootElement;
        Assert.Equal(ManifestVersion, root.GetProperty("version").GetInt32());

        var entries = root.GetProperty("entries");
        Assert.Equal(JsonValueKind.Object, entries.ValueKind);

        var bodies = 0;
        var layers = 0;
        foreach (var body in entries.EnumerateObject())
        {
            bodies++;
            var layerMap = body.Value.GetProperty("layers");
            Assert.Equal(JsonValueKind.Object, layerMap.ValueKind);

            foreach (var layer in layerMap.EnumerateObject())
            {
                var metadata = layer.Value;
                var relative = metadata.GetProperty("file").GetString();
                Assert.False(string.IsNullOrWhiteSpace(relative));

                var path = Path.Combine(assetFolder,
                    relative!.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(path), $"sprite absent du dépôt : {relative}");

                var bytes = File.ReadAllBytes(path);
                Assert.Equal(metadata.GetProperty("bytes").GetInt64(), bytes.LongLength);
                Assert.Equal(metadata.GetProperty("sha256").GetString(),
                    Sha256(bytes), ignoreCase: true);
                Assert.True(IsWebp(bytes), $"sprite qui n'est pas un WebP : {relative}");
                layers++;
            }
        }

        Assert.Equal(ExpectedBodies, bodies);
        Assert.Equal(ExpectedLayers, layers);
    }

    /// <summary>
    /// The other direction: no sprite on disk may be absent from the
    /// manifest. A regeneration that drops a body or a layer leaves the old
    /// files behind, and the first test would still pass because it only
    /// walks the manifest. An orphan weights down the repository and, worse,
    /// tells the next reader that a body exists when it does not.
    /// </summary>
    [Fact]
    public void NoSpriteOnDiskIsMissingFromTheManifest()
    {
        var manifest = RepositoryFile(RelativeManifest);
        var assetFolder = Path.GetDirectoryName(manifest)!;
        var spriteFolder = Path.Combine(assetFolder, "sprites");
        Assert.True(Directory.Exists(spriteFolder),
            $"dossier de sprites absent : {spriteFolder}");

        using var document = JsonDocument.Parse(File.ReadAllText(manifest));
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var body in document.RootElement
            .GetProperty("entries").EnumerateObject())
        {
            foreach (var layer in body.Value.GetProperty("layers").EnumerateObject())
                declared.Add(Normalise(layer.Value.GetProperty("file").GetString()!));
        }

        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(
            spriteFolder, "*.webp", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(assetFolder, path);
            found.Add(Normalise(relative));
        }

        var orphans = new List<string>();
        foreach (var path in found)
        {
            if (!declared.Contains(path))
                orphans.Add(path);
        }

        Assert.True(orphans.Count == 0,
            $"{orphans.Count} sprite(s) absent(s) du manifeste, par exemple : "
            + string.Join(", ", orphans.Take(5)));
        Assert.Equal(declared.Count, found.Count);
    }

    [Fact]
    public void TheManifestDescribesTheBodiesTheWorkshopExports()
    {
        var manifest = RepositoryFile(RelativeManifest);
        using var document = JsonDocument.Parse(File.ReadAllText(manifest));
        var entries = document.RootElement.GetProperty("entries");

        // The two baby bodies are keyed by age stage alone; the others by
        // lineage, sex and age stage, which is what the host recomposes from
        // the appearance features.
        Assert.True(entries.TryGetProperty("nouveau_ne", out _));
        Assert.True(entries.TryGetProperty("quatre_pattes", out _));
        Assert.True(entries.TryGetProperty("sapiens-homme-adulte", out var adult));
        Assert.True(adult.TryGetProperty("layers", out var layers));
        Assert.True(layers.TryGetProperty("corps", out _));
        Assert.True(layers.TryGetProperty("ombre:corps", out _));
    }

    /// <summary>
    /// Absolute path of a repository file, found by walking up from the test
    /// binaries until the solution file shows up. Tests run from
    /// tests/.../bin/Debug/net10.0, and the assets live at the repository
    /// root, so no build setting has to be kept in sync.
    /// </summary>
    private static string RepositoryFile(string relative)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Libert.sln")))
                return Path.Combine(directory.FullName, relative);
            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            $"Libert.sln introuvable au-dessus de {AppContext.BaseDirectory}.");
    }

    private static string Sha256(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>
    /// Forward slashes and no leading separator, so a manifest path written
    /// on one system compares equal to a path built by System.IO on another.
    /// </summary>
    private static string Normalise(string relative)
        => relative.Replace('\\', '/').TrimStart('/');

    /// <summary>A WebP file is a RIFF container whose form type is WEBP.</summary>
    private static bool IsWebp(byte[] bytes)
        => bytes.Length >= 12
            && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F'
            && bytes[3] == 'F'
            && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B'
            && bytes[11] == 'P';
}
