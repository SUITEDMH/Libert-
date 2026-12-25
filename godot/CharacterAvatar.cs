using System;
using System.Collections.Generic;
using Godot;

namespace Libert.Host;

/// <summary>
/// The 2D view of one CHAR-001 character: one sprite per composed layer,
/// stacked in the order the workshop drew them, each tinted by the color
/// the engine recorded in its <c>appearance.layer.*</c> feature.
///
/// The workshop exports one composed sheet per body: nine columns (a still
/// pose, then eight walk frames) and eight rows (the directions, in the
/// workshop order S, SE, E, NE, N, NO, O, SO). Every layer therefore shares
/// one region rectangle, and a direction or frame change rewrites that
/// rectangle instead of rebuilding the stack.
///
/// Two details are reproduced faithfully: shadow layers (the workshop
/// "ombre:" layers, keyed that way in the manifest and written
/// <c>ombre_</c> on disk by the extractor) come first, all of them, at the
/// workshop alpha; then the tinted layers. The fourth pass
/// of the workshop, its dark outline, is not reproduced: it is drawn by
/// offsetting the whole sheet four times, which only makes sense on a
/// canvas. Lining the figure with a shader is a later, separate decision.
/// </summary>
public sealed class CharacterAvatar
{
    /// <summary>Eight walk frames, in columns 1 to 8.</summary>
    public const int WalkFrameCount = WorkshopSpriteSet.Columns - 1;

    // The figure inside a cell is not the whole cell: the workshop shows it
    // through the window (24, 21, 144, 162) of a 192 pixel cell. Everything
    // below is a ratio of the real cell size, read from the texture, so a
    // workshop that exports another cell size still lands on the same spot
    // instead of shifting the figure or slicing the wrong region.
    private const float FigureCenterXRatio = 96f / WorkshopSpriteSet.CellSize;
    private const float FigureCenterYRatio = 102f / WorkshopSpriteSet.CellSize;
    private const float FigureHeightRatio = 162f / WorkshopSpriteSet.CellSize;
    private const float ShadowAlpha = 0.34f;
    private const float TargetHeightPixels = 23f;
    private const double WalkFramesPerSecond = 8d;
    // The manifest keeps the workshop key as-is ("ombre:corps"); only the
    // file name loses the colon, because Windows forbids it in a path.
    private const string ShadowPrefix = "ombre:";

    private readonly List<AtlasTexture> _regions;
    private readonly int _cellSize;
    private int _direction;
    private int _column;

    private CharacterAvatar(Control root, List<AtlasTexture> regions,
        string body, int cellSize, int layerCount, int shadowCount)
    {
        Root = root;
        _regions = regions;
        Body = body;
        _cellSize = cellSize;
        LayerCount = layerCount;
        ShadowCount = shadowCount;
        var scale = TargetHeightPixels / (cellSize * FigureHeightRatio);
        Root.Scale = new Vector2(scale, scale);
    }

    /// <summary>The node to add to the scene: a layer stack, no logic.</summary>
    public Control Root { get; }

    /// <summary>Body key of the manifest this avatar was built from.</summary>
    public string Body { get; }

    /// <summary>Number of tinted layers actually drawn.</summary>
    public int LayerCount { get; }

    /// <summary>Number of shadow layers drawn under them.</summary>
    public int ShadowCount { get; }

    public bool Visible
    {
        get => Root.Visible;
        set => Root.Visible = value;
    }

    /// <summary>
    /// Builds the stack for one body and one ordered list of composed
    /// layers, or returns null when the body is unknown or no layer file
    /// could be read: the host then keeps its placeholder.
    /// </summary>
    public static CharacterAvatar? Build(WorkshopSpriteSet sprites,
        string body, IReadOnlyList<(string Name, string Color)> layers)
    {
        ArgumentNullException.ThrowIfNull(sprites);
        ArgumentNullException.ThrowIfNull(layers);
        if (!sprites.HasBody(body) || layers.Count == 0)
            return null;

        // Resolve every texture first: the cell size is read from the image
        // itself, so nothing is placed until the sheet shape is known.
        var shadows = new List<Texture2D>();
        foreach (var (name, _) in layers)
        {
            var shadow = sprites.Texture(body, ShadowPrefix + name);
            if (shadow is not null)
                shadows.Add(shadow);
        }

        var composed = new List<(Texture2D Texture, Color Tint)>();
        foreach (var (name, color) in layers)
        {
            var texture = sprites.Texture(body, name);
            if (texture is not null)
                composed.Add((texture, ParseHexColor(color)));
        }

        if (composed.Count == 0)
            return null;

        var cellSize = CellSizeOf(composed[0].Texture);
        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        var regions = new List<AtlasTexture>();

        // Pass one: every shadow layer, in the workshop order, before any
        // tinted layer. Shadows are drawn untinted and translucent.
        foreach (var shadow in shadows)
            AddLayer(root, regions, shadow,
                new Color(1f, 1f, 1f, ShadowAlpha), cellSize);

        // Pass two: the composed layers, tinted by the color the engine
        // holds. A layer whose file is missing is skipped, so a body without
        // a beard simply draws no beard.
        foreach (var (texture, tint) in composed)
            AddLayer(root, regions, texture, tint, cellSize);

        return new CharacterAvatar(root, regions, body, cellSize,
            composed.Count, shadows.Count);
    }

    /// <summary>
    /// Cell size of a sheet: one ninth of its width, since the workshop
    /// always exports nine columns. A degenerate width falls back to the
    /// documented 192 so a broken image cannot produce an empty region.
    /// </summary>
    private static int CellSizeOf(Texture2D texture)
    {
        var cell = texture.GetWidth() / WorkshopSpriteSet.Columns;
        return cell > 0 ? cell : WorkshopSpriteSet.CellSize;
    }

    /// <summary>
    /// Chooses the cell of the sheet: row for the direction, column for the
    /// frame. Values are clamped, never trusted from a caller.
    /// </summary>
    public void SetCell(int direction, int column)
    {
        var row = Math.Clamp(direction, 0, WorkshopSpriteSet.Rows - 1);
        var col = Math.Clamp(column, 0, WorkshopSpriteSet.Columns - 1);
        if (row == _direction && col == _column)
            return;

        _direction = row;
        _column = col;
        var region = new Rect2(
            col * _cellSize, row * _cellSize, _cellSize, _cellSize);
        foreach (var atlas in _regions)
            atlas.Region = region;
    }

    /// <summary>Still pose (column 0) while the character does not move.</summary>
    public void Idle() => SetCell(_direction, 0);

    /// <summary>
    /// Walk cycle over eight frames at eight per second, in the given
    /// direction. The elapsed time is the host's animation clock, not the
    /// simulation clock: walking in place must not advance game time.
    /// </summary>
    public void Walk(int direction, double seconds)
    {
        var frame = seconds <= 0d
            ? 0
            : (int)(seconds * WalkFramesPerSecond) % WalkFrameCount;
        SetCell(direction, 1 + frame);
    }

    /// <summary>Centres the figure on a point of the 2D map.</summary>
    public void PlaceAt(Vector2 mapPoint)
        => Root.Position = mapPoint
            - new Vector2(
                _cellSize * FigureCenterXRatio,
                _cellSize * FigureCenterYRatio) * Root.Scale;

    /// <summary>
    /// Maps a movement step to the workshop row order. World X grows east
    /// and world Y grows south, like the map; the workshop lists the
    /// directions starting from the south and turning clockwise.
    /// </summary>
    public static int DirectionOf(int dx, int dy) => (dx, dy) switch
    {
        (0, 1) => 0,     // S
        (1, 1) => 1,     // SE
        (1, 0) => 2,     // E
        (1, -1) => 3,    // NE
        (0, -1) => 4,    // N
        (-1, -1) => 5,   // NO
        (-1, 0) => 6,    // O
        _ => 7           // SO
    };

    /// <summary>
    /// Turns the "#rrggbb" value stored by the engine into a tint. The
    /// bridge already refuses anything else, so a malformed value here means
    /// a corrupted save: the layer is drawn untinted rather than dropped.
    /// </summary>
    private static Color ParseHexColor(string value)
    {
        if (value.Length != 7 || value[0] != '#')
            return Colors.White;

        var red = HexPair(value, 1);
        var green = HexPair(value, 3);
        var blue = HexPair(value, 5);
        if (red < 0 || green < 0 || blue < 0)
            return Colors.White;

        return new Color(red / 255f, green / 255f, blue / 255f);
    }

    /// <summary>Value of two hexadecimal digits, or -1 when either is not.</summary>
    private static int HexPair(string value, int start)
    {
        var high = HexDigit(value[start]);
        var low = HexDigit(value[start + 1]);
        return high < 0 || low < 0 ? -1 : high * 16 + low;
    }

    private static int HexDigit(char value) => value switch
    {
        >= '0' and <= '9' => value - '0',
        >= 'a' and <= 'f' => value - 'a' + 10,
        >= 'A' and <= 'F' => value - 'A' + 10,
        _ => -1
    };

    private static void AddLayer(Control root, List<AtlasTexture> regions,
        Texture2D texture, Color modulate, int cellSize)
    {
        var atlas = new AtlasTexture
        {
            Atlas = texture,
            Region = new Rect2(0f, 0f, cellSize, cellSize)
        };
        var rect = new TextureRect
        {
            Texture = atlas,
            Position = Vector2.Zero,
            Size = new Vector2(cellSize, cellSize),
            Modulate = modulate,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = CanvasItem.TextureFilterEnum.Linear
        };
        root.AddChild(rect);
        regions.Add(atlas);
    }
}
