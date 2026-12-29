using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Libert.Characters.Tests;

/// <summary>
/// Adversarial tests for CHAR-001 packaging: a manifest is an untrusted index,
/// not permission to read arbitrary files or publish unverified bytes.
/// </summary>
public sealed class Char001AssetPackagerTests : IDisposable
{
    private const string SpritePath = "sprites/sapiens-homme-adulte/corps.webp";
    private readonly string _root = Path.Combine(Path.GetTempPath(),
        $"libert-char001-{Guid.NewGuid():N}");

    [Theory]
    [InlineData("sprites/body.webp")]
    [InlineData("sprites/a/b.webp")]
    [InlineData(SpritePath)]
    public void AcceptsOnlyRelativeSpritePaths(string path)
    {
        Assert.True(Char001AssetPath.TryNormalize(path, out var normalized));
        Assert.Equal(path, normalized);
    }

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("sprites/../../secret.txt")]
    [InlineData("sprites/a/../body.webp")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("https://example.test/sprite.webp")]
    [InlineData("assets/sprites/body.webp")]
    [InlineData("sprites//body.webp")]
    [InlineData("sprites/")]
    [InlineData(" sprites/body.webp ")]
    [InlineData("sprites/\\..\\secret.txt")]
    [InlineData("sprites/corps/%2e%2e/secret.txt")]
    [InlineData("sprites/.hidden/body.webp")]
    [InlineData("sprites/.../body.webp")]
    public void RefusesPathsThatEscapeOrDoNotNameASprite(string path)
    {
        Assert.False(Char001AssetPath.TryNormalize(path, out _));
    }

    [Fact]
    public void PackagesTheManifestAndOriginalSpritesAsUnimportedFiles()
    {
        var source = MakeSource();
        var output = Path.Combine(_root, "godot", "assets", "characters", "CHAR-001");

        var result = Char001AssetPackager.Prepare(source, output);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(1, result.Value.SpriteFiles);
        Assert.True(File.Exists(Path.Combine(output, "donnees.json")));
        var sprite = Path.Combine(output, "sprites", "sapiens-homme-adulte",
            "corps.webp.bin");
        Assert.True(File.Exists(sprite));
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, PlatformPath(SpritePath))),
            File.ReadAllBytes(sprite));
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, "donnees.json")),
            File.ReadAllBytes(Path.Combine(output, "donnees.json")));
    }

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("sprites/../../../secret.txt")]
    [InlineData("sprites/corps/%2e%2e/secret.txt")]
    public void RefusesAnEscapingManifestWithoutTouchingTheDestination(
        string declaredPath)
    {
        var source = MakeSource();
        WriteManifest(source, declaredPath, SpriteBytes("original").Length,
            Convert.ToHexString(SHA256.HashData(SpriteBytes("original"))));
        var output = Path.Combine(_root, "output");
        Directory.CreateDirectory(output);
        var marker = Path.Combine(output, "keep.txt");
        File.WriteAllText(marker, "previous package");

        var result = Char001AssetPackager.Prepare(source, output);

        Assert.True(result.IsFailure);
        Assert.Equal("char001.unsafe_path", result.Error!.Code);
        Assert.Equal("previous package", File.ReadAllText(marker));
        Assert.False(File.Exists(Path.Combine(output, "donnees.json")));
    }

    [Fact]
    public void RefusesAChangedSpriteEvenWhenItsPathIsSafe()
    {
        var source = MakeSource();
        WriteManifest(source, SpritePath, SpriteBytes("original").Length,
            Convert.ToHexString(SHA256.HashData(SpriteBytes("original"))));
        File.WriteAllBytes(Path.Combine(source, PlatformPath(SpritePath)),
            SpriteBytes("modified"));
        var output = Path.Combine(_root, "output");
        Directory.CreateDirectory(output);
        var marker = Path.Combine(output, "keep.txt");
        File.WriteAllText(marker, "previous package");

        var result = Char001AssetPackager.Prepare(source, output);

        Assert.Equal("char001.integrity_mismatch", result.Error?.Code);
        Assert.Equal("previous package", File.ReadAllText(marker));
    }

    [Fact]
    public void RefusesAChangedDeclaredSize()
    {
        var source = MakeSource();
        WriteManifest(source, SpritePath, SpriteBytes("original").Length + 1,
            Convert.ToHexString(SHA256.HashData(SpriteBytes("original"))));

        var result = Char001AssetPackager.Prepare(source,
            Path.Combine(_root, "output"));

        Assert.Equal("char001.integrity_mismatch", result.Error?.Code);
    }

    [Fact]
    public void RefusesAMissingSprite()
    {
        var source = MakeSource();
        File.Delete(Path.Combine(source, PlatformPath(SpritePath)));

        var missing = Char001AssetPackager.Prepare(source,
            Path.Combine(_root, "missing-output"));

        Assert.Equal("char001.missing_sprite", missing.Error?.Code);
    }

    [Fact]
    public void RefusesADuplicatedManifestPath()
    {
        var source = MakeSource();
        var layer = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["file"] = SpritePath,
            ["bytes"] = SpriteBytes("original").Length,
            ["sha256"] = Convert.ToHexString(SHA256.HashData(SpriteBytes("original")))
        });
        var manifest = "{\"version\":1,\"entries\":{\"corps\":{\"layers\":{"
            + "\"one\":" + layer + ",\"two\":" + layer + "}}}}";
        File.WriteAllText(Path.Combine(source, "donnees.json"), manifest);

        var result = Char001AssetPackager.Prepare(source,
            Path.Combine(_root, "duplicate-output"));

        Assert.Equal("char001.invalid_manifest", result.Error?.Code);
    }

    [Fact]
    public void RefusesDuplicateJsonPropertiesAsAnInvalidManifest()
    {
        var source = MakeSource();
        File.WriteAllText(Path.Combine(source, "donnees.json"),
            "{\"version\":1,\"version\":1,\"entries\":{}}");

        var result = Char001AssetPackager.Prepare(source,
            Path.Combine(_root, "duplicate-json-output"));

        Assert.Equal("char001.invalid_manifest", result.Error?.Code);
    }

    [Fact]
    public void RefusesAnUnsupportedManifestVersion()
    {
        var source = MakeSource();
        var manifest = File.ReadAllText(Path.Combine(source, "donnees.json"))
            .Replace("\"version\": 1", "\"version\": 2");
        File.WriteAllText(Path.Combine(source, "donnees.json"), manifest);

        var result = Char001AssetPackager.Prepare(source,
            Path.Combine(_root, "output"));

        Assert.Equal("char001.invalid_manifest", result.Error?.Code);
    }

    [Fact]
    public void RefusesNonWebpBytesEvenWhenTheirIntegrityMetadataMatches()
    {
        var source = MakeSource();
        var bytes = Encoding.ASCII.GetBytes("not a webp");
        File.WriteAllBytes(Path.Combine(source, PlatformPath(SpritePath)), bytes);
        WriteManifest(source, SpritePath, bytes.Length,
            Convert.ToHexString(SHA256.HashData(bytes)));

        var result = Char001AssetPackager.Prepare(source,
            Path.Combine(_root, "output"));

        Assert.Equal("char001.invalid_sprite", result.Error?.Code);
    }

    [Fact]
    public void RefusesSourceAndDestinationNestedInsideEachOther()
    {
        var source = MakeSource();
        var result = Char001AssetPackager.Prepare(source,
            Path.Combine(source, "godot-assets"));

        Assert.Equal("char001.invalid_path", result.Error?.Code);
    }

    [Fact]
    public void RefusesASymbolicLinkThatEscapesTheSourceFolder()
    {
        // Windows CI does not consistently grant SeCreateSymbolicLinkPrivilege.
        // The lexical traversal cases above remain platform-independent.
        if (OperatingSystem.IsWindows())
            return;

        var source = MakeSource();
        var outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllBytes(Path.Combine(outside, "corps.webp"), SpriteBytes("original"));
        var link = Path.Combine(source, "sprites", "sapiens-homme-adulte");
        Directory.Delete(link, recursive: true);
        Directory.CreateSymbolicLink(link, outside);

        var result = Char001AssetPackager.Prepare(source,
            Path.Combine(_root, "output"));

        Assert.Equal("char001.unsafe_path", result.Error?.Code);
        Assert.False(Directory.Exists(Path.Combine(_root, "output")));
    }

    [Fact]
    public void PackagesTheCommittedManifestAndAllItsSprites()
    {
        var source = RepositoryFile("assets/characters/CHAR-001");
        var output = Path.Combine(_root, "committed-package");

        var result = Char001AssetPackager.Prepare(source, output);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(768, result.Value.SpriteFiles);
        Assert.Equal(26, CountBodies(output));
        var copied = Directory.EnumerateFiles(output, "*.webp.bin",
            SearchOption.AllDirectories).ToArray();
        Assert.Equal(768, copied.Length);
        Assert.All(copied, path => Assert.True(new FileInfo(path).Length > 12));
    }

    private string MakeSource()
    {
        var source = Path.Combine(_root, "source");
        Directory.CreateDirectory(Path.GetDirectoryName(
            Path.Combine(source, PlatformPath(SpritePath)))!);
        File.WriteAllBytes(Path.Combine(source, PlatformPath(SpritePath)),
            SpriteBytes("original"));
        WriteManifest(source, SpritePath, SpriteBytes("original").Length,
            Convert.ToHexString(SHA256.HashData(SpriteBytes("original"))));
        return source;
    }

    private static byte[] SpriteBytes(string payload)
        => [.. "RIFF".Select(c => (byte)c), 0, 0, 0, 0,
            .. "WEBP".Select(c => (byte)c), .. Encoding.ASCII.GetBytes(payload)];

    private static void WriteManifest(string source, string path, long bytes,
        string hash)
    {
        var manifest = JsonSerializer.Serialize(new
        {
            version = 1,
            entries = new Dictionary<string, object>
            {
                ["sapiens-homme-adulte"] = new Dictionary<string, object>
                {
                    ["layers"] = new Dictionary<string, object>
                    {
                        ["corps"] = new Dictionary<string, object>
                        {
                            ["file"] = path,
                            ["bytes"] = bytes,
                            ["sha256"] = hash
                        }
                    }
                }
            }
        }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(source, "donnees.json"), manifest);
    }

    private static int CountBodies(string output)
    {
        using var document = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(output, "donnees.json")));
        return document.RootElement.GetProperty("entries")
            .EnumerateObject().Count();
    }

    private static string PlatformPath(string relative)
        => relative.Replace('/', Path.DirectorySeparatorChar);

    private static string RepositoryFile(string relative)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Libert.sln")))
                return Path.Combine(directory.FullName, relative);
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Libert.sln introuvable.");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
