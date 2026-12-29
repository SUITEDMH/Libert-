using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;
using Libert.Characters;

namespace Libert.Host;

/// <summary>
/// Read-only access to the CHAR-001 sprites produced by
/// tools/extract_char001.py and prepared for Godot by PrepareChar001Assets.
///
/// The prepared folder lives below res:// and contains the original WebP bytes
/// with a .bin suffix. That suffix deliberately prevents Godot from importing
/// them as textures: FileAccess can then read the original bytes from both the
/// editor and an exported PCK/Android APK. External folders remain available
/// for art iteration on the desktop, but are never required by an export.
///
/// Nothing here reads the engine store. This class is a view concern of the
/// Godot host only (ARCH-001 section 4): the engine never sees a texture, a
/// path or a pixel.
/// </summary>
public sealed class WorkshopSpriteSet
{
    /// <summary>Cell of the composed sheet: 9 columns by 8 rows.</summary>
    public const int CellSize = 192;

    /// <summary>Column 0 is the still pose, columns 1 to 8 the walk cycle.</summary>
    public const int Columns = 9;

    /// <summary>One row per direction, in the workshop order.</summary>
    public const int Rows = 8;

    /// <summary>Only the manifest version this host knows how to read.</summary>
    public const int ManifestVersion = 1;

    /// <summary>
    /// Cell size the sheets are reduced to before they reach the GPU. A
    /// 192 pixel cell sheet is 1728 by 1536, which costs 10.6 MB of video
    /// memory once decoded; twelve of them for one character would spend
    /// more than 120 MB to draw a figure 23 pixels tall. Forty-eight keeps
    /// the figure twice the size it is drawn at, so nothing visible is lost.
    /// </summary>
    public const int TargetCellSize = 48;

    private const string ManifestName = "donnees.json";
    private const string SpriteFolder = "sprites";
    private static readonly string[] SpriteSuffixes = [".bin", string.Empty];

    private readonly Dictionary<string, Dictionary<string, SpriteLayer>> _entries;
    private readonly Dictionary<string, Texture2D?> _textures;

    private WorkshopSpriteSet(string manifestRoot, string spriteRoot,
        Dictionary<string, Dictionary<string, SpriteLayer>> entries)
    {
        ManifestRoot = manifestRoot;
        SpriteRoot = spriteRoot;
        _entries = entries;
        _textures = new Dictionary<string, Texture2D?>(StringComparer.Ordinal);
    }

    /// <summary>Folder holding the manifest, for logs and diagnostics.</summary>
    public string ManifestRoot { get; }

    /// <summary>Folder holding the sprites, which may sit elsewhere on desktop.</summary>
    public string SpriteRoot { get; }

    /// <summary>Number of bodies the manifest describes.</summary>
    public int BodyCount => _entries.Count;

    /// <summary>
    /// Loads the manifest through Godot.FileAccess. The prepared res:// folder
    /// is preferred for a self-contained export; the old absolute desktop
    /// locations are only fallbacks and use the same Godot file API.
    /// </summary>
    public static WorkshopSpriteSet? TryLoad()
    {
        foreach (var root in CandidateRoots())
        {
            var manifestPath = Combine(root, ManifestName);
            if (!Godot.FileAccess.FileExists(manifestPath))
                continue;

            try
            {
                var bytes = ReadAllBytes(manifestPath);
                if (bytes is null)
                {
                    GD.PushWarning($"[Libert] CHAR-001 : manifeste illisible {manifestPath}");
                    return null;
                }

                var entries = ParseManifest(System.Text.Encoding.UTF8.GetString(bytes));
                return new WorkshopSpriteSet(root, Combine(root, SpriteFolder), entries);
            }
            catch (Exception exception)
            {
                // Do not fall through to another manifest after finding an
                // unsafe or corrupt prepared package: that would hide the error.
                GD.PushWarning($"[Libert] CHAR-001 : manifeste refusé ({exception.Message})");
                return null;
            }
        }

        GD.Print("[Libert] CHAR-001 : manifeste introuvable, sprites ignorés; "
            + "exécutez PrepareChar001Assets avant l'export");
        return null;
    }

    /// <summary>True when the manifest describes this body.</summary>
    public bool HasBody(string body) => _entries.ContainsKey(body);

    /// <summary>True when this body ships this exact layer file.</summary>
    public bool HasLayer(string body, string layer)
        => _entries.TryGetValue(body, out var layers)
            && layers.ContainsKey(layer);

    /// <summary>
    /// Decoded texture of one layer of one body, or null when the body, the
    /// layer, the file or its integrity check is missing. Results are cached:
    /// a layer is decoded once per run, not once per frame.
    /// </summary>
    public Texture2D? Texture(string body, string layer)
    {
        var key = body + "/" + layer;
        if (_textures.TryGetValue(key, out var cached))
            return cached;

        Texture2D? texture = null;
        if (_entries.TryGetValue(body, out var layers)
            && layers.TryGetValue(layer, out var sprite))
        {
            var path = ResolveFile(sprite.RelativePath);
            byte[]? bytes = null;
            try
            {
                bytes = path is null ? null : ReadAllBytes(path);
            }
            catch (Exception exception)
            {
                GD.PushWarning(
                    $"[Libert] CHAR-001 : lecture impossible {path} ({exception.Message})");
            }
            if (path is not null && bytes is not null)
            {
                if (bytes.LongLength != sprite.Bytes
                    || !string.Equals(Sha256(bytes), sprite.Sha256,
                        StringComparison.OrdinalIgnoreCase))
                {
                    GD.PushWarning($"[Libert] CHAR-001 : empreinte refusée {path}");
                }
                else
                {
                    // In Godot 4.8 the from-buffer decoder is an instance
                    // method that fills the image and reports through Error.
                    try
                    {
                        var image = new Image();
                        var error = image.LoadWebpFromBuffer(bytes);
                        if (error == Error.Ok && !image.IsEmpty())
                        {
                            Shrink(image);
                            texture = ImageTexture.CreateFromImage(image);
                        }
                        else if (error != Error.Ok)
                        {
                            GD.PushWarning(
                                $"[Libert] CHAR-001 : sprite illisible {path} ({error})");
                        }
                    }
                    catch (Exception exception)
                    {
                        GD.PushWarning(
                            $"[Libert] CHAR-001 : sprite illisible {path} ({exception.Message})");
                    }
                }
            }
        }

        _textures[key] = texture;
        return texture;
    }

    /// <summary>
    /// Halves a sheet until its cells reach <see cref="TargetCellSize"/>.
    /// Halving is used rather than one bilinear resize because it filters
    /// the whole neighbourhood: a four times reduction in one pass on
    /// hard-edged pixel art loses detail instead of averaging it.
    /// </summary>
    private static void Shrink(Image image)
    {
        for (var pass = 0; pass < 8; pass++)
        {
            if (image.GetWidth() / Columns <= TargetCellSize)
                return;
            if (image.GetWidth() % 2 != 0 || image.GetHeight() % 2 != 0)
                return;
            image.ShrinkX2();
        }
    }

    /// <summary>
    /// Candidate folders, most specific first. The prepared res:// folder is
    /// the export path. Absolute paths are desktop-only fallbacks; no file is
    /// read with System.IO, so the same code also works inside a PCK.
    /// </summary>
    private static List<string> CandidateRoots()
    {
        var roots = new List<string>();

        var overridden = System.Environment.GetEnvironmentVariable(
            "LIBERT_CHAR001_SPRITES");
        if (!string.IsNullOrWhiteSpace(overridden))
            roots.Add(System.IO.Path.GetFullPath(overridden.Trim()));

        roots.Add("res://assets/characters/CHAR-001");

        var project = OS.HasFeature("android")
            ? string.Empty
            : ProjectSettings.GlobalizePath("res://");
        if (!string.IsNullOrEmpty(project))
        {
            var godot = System.IO.Path.GetFullPath(project);
            roots.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(
                godot, "..", "assets", "characters", "CHAR-001")));
            roots.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(
                godot, "..", "..", "Production_Artistique",
                "assets", "characters", "CHAR-001")));
        }

        return roots;
    }

    private string? ResolveFile(string relative)
    {
        if (!relative.StartsWith(Char001AssetPath.SpritePrefix,
                StringComparison.Ordinal))
            return null;
        var file = relative.Substring(Char001AssetPath.SpritePrefix.Length);

        // Prepared exports contain .webp.bin. The unsuffixed name keeps the
        // desktop art-folder fallback useful without importing the texture.
        foreach (var suffix in SpriteSuffixes)
        {
            var candidate = Combine(SpriteRoot, file + suffix);
            if (Godot.FileAccess.FileExists(candidate))
                return candidate;
        }
        return null;
    }

    private static Dictionary<string, Dictionary<string, SpriteLayer>> ParseManifest(
        string manifest)
    {
        using var document = JsonDocument.Parse(manifest,
            new JsonDocumentOptions { AllowDuplicateProperties = false });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("le manifeste n'est pas un objet JSON");

        if (!root.TryGetProperty("version", out var version)
            || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var number)
            || number != ManifestVersion)
            throw new FormatException(
                $"version de manifeste inconnue (attendu {ManifestVersion})");

        if (!root.TryGetProperty("entries", out var entriesElement)
            || entriesElement.ValueKind != JsonValueKind.Object)
            throw new FormatException("le manifeste n'a pas d'entrées");

        var entries = new Dictionary<string, Dictionary<string, SpriteLayer>>(
            StringComparer.Ordinal);
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var body in entriesElement.EnumerateObject())
        {
            if (body.Value.ValueKind != JsonValueKind.Object
                || !body.Value.TryGetProperty("layers", out var layersElement)
                || layersElement.ValueKind != JsonValueKind.Object)
                throw new FormatException($"corps '{body.Name}' sans couches valides");

            var layers = new Dictionary<string, SpriteLayer>(StringComparer.Ordinal);
            foreach (var layer in layersElement.EnumerateObject())
            {
                if (layer.Value.ValueKind != JsonValueKind.Object
                    || !layer.Value.TryGetProperty("file", out var file)
                    || file.ValueKind != JsonValueKind.String
                    || !Char001AssetPath.TryNormalize(file.GetString(),
                        out var relative))
                    throw new FormatException(
                        $"couche '{body.Name}/{layer.Name}' avec un chemin refusé");
                if (!seenPaths.Add(relative))
                    throw new FormatException($"chemin de sprite dupliqué: {relative}");
                if (!layer.Value.TryGetProperty("bytes", out var bytesElement)
                    || bytesElement.ValueKind != JsonValueKind.Number
                    || !bytesElement.TryGetInt64(out var expectedBytes)
                    || expectedBytes <= 0
                    || !layer.Value.TryGetProperty("sha256", out var hashElement)
                    || hashElement.ValueKind != JsonValueKind.String
                    || !IsSha256(hashElement.GetString()))
                    throw new FormatException(
                        $"couche '{body.Name}/{layer.Name}' sans intégrité valide");
                layers.Add(layer.Name,
                    new SpriteLayer(relative, expectedBytes, hashElement.GetString()!));
            }

            if (layers.Count > 0)
                entries.Add(body.Name, layers);
        }

        if (entries.Count == 0)
            throw new FormatException("le manifeste ne contient aucune couche");
        return entries;
    }

    private static byte[]? ReadAllBytes(string path)
    {
        using var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
        if (file is null)
            return null;
        return file.GetBuffer(checked((long)file.GetLength()));
    }

    private static string Combine(string root, string relative)
        => root.EndsWith("/", StringComparison.Ordinal)
            ? root + relative
            : root + "/" + relative;

    private static string Sha256(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes));

    private static bool IsSha256(string? value)
        => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private sealed record SpriteLayer(
        string RelativePath, long Bytes, string Sha256);
}
