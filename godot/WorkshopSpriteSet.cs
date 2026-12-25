using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Libert.Host;

/// <summary>
/// Read-only access to the CHAR-001 sprites produced by
/// tools/extract_char001.py: where the generated folder is, which layers
/// each body contains, and the decoded textures, cached per file.
///
/// The manifest (donnees.json) is committed and versioned; the sprite
/// files are gitignored generated artifacts, so the folder may be absent
/// on a fresh clone. Every lookup therefore answers "absent" instead of
/// throwing, and the host falls back to the placeholder square: a missing
/// sprite must never stop the simulation.
///
/// Nothing here reads the engine store. This class is a view concern of
/// the Godot host only (ARCH-001 section 4): the engine never sees a
/// texture, a path or a pixel.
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
    private const string RelativeSpritePrefix = "sprites/";

    private readonly Dictionary<string, Dictionary<string, string>> _entries;
    private readonly Dictionary<string, Texture2D?> _textures;

    private WorkshopSpriteSet(string manifestRoot, string spriteRoot,
        Dictionary<string, Dictionary<string, string>> entries)
    {
        ManifestRoot = manifestRoot;
        SpriteRoot = spriteRoot;
        _entries = entries;
        _textures = new Dictionary<string, Texture2D?>(StringComparer.Ordinal);
    }

    /// <summary>Folder holding the manifest, for logs and diagnostics.</summary>
    public string ManifestRoot { get; }

    /// <summary>Folder holding the sprites, which may sit elsewhere.</summary>
    public string SpriteRoot { get; }

    /// <summary>Number of bodies the manifest describes.</summary>
    public int BodyCount => _entries.Count;

    /// <summary>
    /// Loads the manifest and locates the sprite folder, or returns null
    /// when either is absent: the caller keeps its fallback.
    /// </summary>
    public static WorkshopSpriteSet? TryLoad()
    {
        var manifest = FindManifest(out var root);
        if (manifest is null)
        {
            GD.Print("[Libert] CHAR-001 : manifeste introuvable, sprites ignorés");
            return null;
        }

        var spriteRoot = FindSpriteRoot();
        if (spriteRoot is null)
        {
            GD.Print("[Libert] CHAR-001 : dossier sprites/ introuvable, "
                + "lancez tools/extract_char001.py --out assets/characters/CHAR-001");
            return null;
        }

        try
        {
            var entries = ParseManifest(manifest);
            if (entries is null)
                return null;
            return new WorkshopSpriteSet(root!, spriteRoot, entries);
        }
        catch (Exception exception)
        {
            GD.PushWarning($"[Libert] CHAR-001 : manifeste illisible ({exception.Message})");
            return null;
        }
    }

    /// <summary>True when the manifest describes this body.</summary>
    public bool HasBody(string body) => _entries.ContainsKey(body);

    /// <summary>True when this body ships this exact layer file.</summary>
    public bool HasLayer(string body, string layer)
        => _entries.TryGetValue(body, out var layers)
            && layers.ContainsKey(layer);

    /// <summary>
    /// Decoded texture of one layer of one body, or null when the body,
    /// the layer or the file is missing. Results are cached: a layer is
    /// decoded once per run, not once per frame.
    /// </summary>
    public Texture2D? Texture(string body, string layer)
    {
        var key = body + "/" + layer;
        if (_textures.TryGetValue(key, out var cached))
            return cached;

        Texture2D? texture = null;
        if (_entries.TryGetValue(body, out var layers)
            && layers.TryGetValue(layer, out var relative))
        {
            var path = ResolveFile(relative);
            if (path is not null)
            {
                // In Godot 4.8 the from-buffer decoder is an instance
                // method that fills the image and reports through Error;
                // older documentation shows it as a static factory. Filling
                // a fresh Image is the shape this SDK binds.
                try
                {
                    var image = new Image();
                    var error = image.LoadWebpFromBuffer(File.ReadAllBytes(path));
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

        _textures[key] = texture;
        return texture;
    }

    /// <summary>
    /// Halves a sheet until its cells reach <see cref="TargetCellSize"/>.
    /// Halving is used rather than one bilinear resize because it filters
    /// the whole neighbourhood: a four times reduction in one pass on
    /// hard-edged pixel art loses detail instead of averaging it. Sheets
    /// that cannot be halved evenly are left as they are, and the avatar
    /// reads its cell size from the image, so both cases stay correct.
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
    /// Candidate folders, most specific first: an explicit override, the
    /// committed asset folder of this repository, then the art folder the
    /// designer keeps next to it (Production_Artistique).
    /// </summary>
    private static List<string> CandidateRoots()
    {
        var roots = new List<string>();

        var overridden = System.Environment.GetEnvironmentVariable(
            "LIBERT_CHAR001_SPRITES");
        if (!string.IsNullOrWhiteSpace(overridden))
            roots.Add(Path.GetFullPath(overridden.Trim()));

        var project = ProjectSettings.GlobalizePath("res://");
        if (!string.IsNullOrEmpty(project))
        {
            var godot = Path.GetFullPath(project);
            roots.Add(Path.GetFullPath(Path.Combine(
                godot, "assets", "characters", "CHAR-001")));
            roots.Add(Path.GetFullPath(Path.Combine(
                godot, "..", "assets", "characters", "CHAR-001")));
            roots.Add(Path.GetFullPath(Path.Combine(
                godot, "..", "..", "Production_Artistique",
                "assets", "characters", "CHAR-001")));
        }

        return roots;
    }

    private static string? FindManifest(out string? root)
    {
        foreach (var candidate in CandidateRoots())
        {
            var manifest = Path.Combine(candidate, ManifestName);
            if (File.Exists(manifest))
            {
                root = candidate;
                return manifest;
            }
        }

        root = null;
        return null;
    }

    private static string? FindSpriteRoot()
    {
        foreach (var candidate in CandidateRoots())
        {
            var sprites = Path.Combine(candidate, SpriteFolder);
            if (Directory.Exists(sprites))
                return Path.GetFullPath(sprites);
        }

        return null;
    }

    private string? ResolveFile(string relative)
    {
        var normalised = relative.Replace('\\', '/');
        if (normalised.StartsWith(RelativeSpritePrefix, StringComparison.Ordinal))
            normalised = normalised.Substring(RelativeSpritePrefix.Length);

        var full = Path.GetFullPath(Path.Combine(
            SpriteRoot, normalised.Replace('/', Path.DirectorySeparatorChar)));
        return File.Exists(full) ? full : null;
    }

    private static Dictionary<string, Dictionary<string, string>>? ParseManifest(
        string manifest)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(manifest));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            GD.PushWarning("[Libert] CHAR-001 : le manifeste n'est pas un objet JSON");
            return null;
        }

        // The project refuses unknown versions instead of guessing (ARCH-001
        // section 11): a newer manifest means a newer host is needed.
        if (!root.TryGetProperty("version", out var version)
            || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var number)
            || number != ManifestVersion)
        {
            GD.PushWarning(
                $"[Libert] CHAR-001 : version de manifeste inconnue (attendu {ManifestVersion})");
            return null;
        }

        if (!root.TryGetProperty("entries", out var entriesElement)
            || entriesElement.ValueKind != JsonValueKind.Object)
        {
            GD.PushWarning("[Libert] CHAR-001 : le manifeste n'a pas d'entrées");
            return null;
        }

        var entries = new Dictionary<string, Dictionary<string, string>>(
            StringComparer.Ordinal);
        foreach (var body in entriesElement.EnumerateObject())
        {
            if (body.Value.ValueKind != JsonValueKind.Object)
                continue;
            if (!body.Value.TryGetProperty("layers", out var layersElement)
                || layersElement.ValueKind != JsonValueKind.Object)
                continue;

            var layers = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var layer in layersElement.EnumerateObject())
            {
                if (layer.Value.ValueKind != JsonValueKind.Object)
                    continue;
                if (layer.Value.TryGetProperty("file", out var file)
                    && file.ValueKind == JsonValueKind.String
                    && file.GetString() is { Length: > 0 } path)
                    layers[layer.Name] = path;
            }

            if (layers.Count > 0)
                entries[body.Name] = layers;
        }

        return entries.Count > 0 ? entries : null;
    }
}
