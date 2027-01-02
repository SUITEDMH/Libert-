using Godot;
using Libert.Core.Identity;
using Libert.World;

namespace Libert.Host;

/// <summary>
/// The small 3D room of the first 2D-to-3D transition (ARCH-001 §13): a
/// floor sized like the zone it represents, four walls, an unshaded player
/// cube projected from the Location component, and a camera that follows
/// it. The scene is only a view: it reads the player position when it is
/// instanced and hands a whole-unit position back when it is closed; the
/// session keeps running the whole time. Materials are unshaded so the
/// room looks the same on every renderer until lighting gets its own pass.
/// </summary>
public partial class RoomView : Node3D
{
    private const float MoveSpeedUnitsPerSecond = 30f;
    private const float CubeHalfExtent = 0.6f;
    private const float StoneHalfExtent = 0.3f;
    private const float NpcHalfExtent = 0.5f;
    private const float NpcSimpleHeight = 0.02f;
    private static readonly Vector3 CameraOffset = new(0f, 22f, 16f);

    private readonly ZoneBounds _bounds;
    private readonly WorldPosition _start;
    private readonly List<NpcVisual> _npcMeshes = [];
    private MeshInstance3D? _cube;
    private MeshInstance3D? _stone;
    private Camera3D? _camera;
    private StandardMaterial3D? _npcMaterial;
    private BoxMesh? _npcDetailedMesh;
    private PlaneMesh? _npcSimpleMesh;

    private sealed class NpcVisual
    {
        public NpcVisual(MeshInstance3D node, BoxMesh detailedMesh, PlaneMesh simpleMesh)
        {
            Node = node;
            DetailedMesh = detailedMesh;
            SimpleMesh = simpleMesh;
        }

        public MeshInstance3D Node { get; }
        public BoxMesh DetailedMesh { get; }
        public PlaneMesh SimpleMesh { get; }
        public bool IsDetailed { get; set; } = true;
    }

    public RoomView(ZoneBounds bounds, WorldPosition start)
    {
        _bounds = bounds;
        _start = start;
    }

    public override void _Ready()
    {
        var width = _bounds.MaxX - _bounds.MinX + 1;
        var depth = _bounds.MaxY - _bounds.MinY + 1;
        var centerX = _bounds.MinX + width / 2f;
        var centerZ = _bounds.MinY + depth / 2f;

        // The floor covers the same inclusive cells as the 2D overlay, its
        // top face sits at y = 0, and the walls straddle the zone edges.
        AddChild(MakeBox(new Vector3(width, 0.2f, depth),
            new Vector3(centerX, -0.1f, centerZ),
            new Color(0.35f, 0.45f, 0.28f)));
        AddChild(MakeBox(new Vector3(width, 2f, 0.2f),
            new Vector3(centerX, 1f, _bounds.MinY),
            new Color(0.30f, 0.34f, 0.40f)));
        AddChild(MakeBox(new Vector3(width, 2f, 0.2f),
            new Vector3(centerX, 1f, _bounds.MaxY + 1),
            new Color(0.30f, 0.34f, 0.40f)));
        AddChild(MakeBox(new Vector3(0.2f, 2f, depth),
            new Vector3(_bounds.MinX, 1f, centerZ),
            new Color(0.30f, 0.34f, 0.40f)));
        AddChild(MakeBox(new Vector3(0.2f, 2f, depth),
            new Vector3(_bounds.MaxX + 1, 1f, centerZ),
            new Color(0.30f, 0.34f, 0.40f)));

        var cubeSize = CubeHalfExtent * 2f;
        _cube = MakeBox(new Vector3(cubeSize, cubeSize, cubeSize),
            new Vector3(_start.X, CubeHalfExtent, _start.Y),
            new Color(1f, 0.65f, 0.2f));
        AddChild(_cube);

        // The pickable stone of the first3D activity: a small box the host
        // moves every frame while the player carries it. The exact position
        // comes from the host right after the room enters the tree.
        _stone = MakeBox(new Vector3(1f, 0.6f, 1f),
            Vector3.Zero, new Color(0.55f, 0.52f, 0.48f));
        AddChild(_stone);

        // MakeCurrent only counts once the node is in the tree: setting
        // Current before AddChild would leave the scene without a camera
        // and the room invisible.
        _camera = new Camera3D();
        AddChild(_camera);
        _camera.MakeCurrent();
        _camera.Position = _cube.Position + CameraOffset;
        _camera.LookAt(_cube.Position);

        GD.Print($"[Libert] salle prête : dans l'arbre={IsInsideTree()}, "
            + $"enfants={GetChildCount()}, caméra={_camera.Current}, "
            + $"pos_cam={_camera.Position}");
    }

    public override void _Process(double delta)
    {
        if (_cube is null || _camera is null)
            return;
        if (Libert.Host.MiniJeuxUi.MiniJeuxOverlay.EstOuvert)
            return;

        var x = 0f;
        var z = 0f;
        if (Input.IsPhysicalKeyPressed(Key.A) || Input.IsPhysicalKeyPressed(Key.Q)
            || Input.IsPhysicalKeyPressed(Key.Left))
            x -= 1;
        if (Input.IsPhysicalKeyPressed(Key.D) || Input.IsPhysicalKeyPressed(Key.Right))
            x += 1;
        if (Input.IsPhysicalKeyPressed(Key.W) || Input.IsPhysicalKeyPressed(Key.Z)
            || Input.IsPhysicalKeyPressed(Key.Up))
            z -= 1;
        if (Input.IsPhysicalKeyPressed(Key.S) || Input.IsPhysicalKeyPressed(Key.Down))
            z += 1;

        if (x != 0 || z != 0)
        {
            var length = Mathf.Sqrt(x * x + z * z);
            var next = _cube.Position
                + new Vector3(x, 0, z) / length
                * (MoveSpeedUnitsPerSecond * (float)delta);
            // The cube never leaves the floor: half a cube inside each edge.
            next.X = Mathf.Clamp(next.X,
                _bounds.MinX + CubeHalfExtent, _bounds.MaxX + CubeHalfExtent);
            next.Z = Mathf.Clamp(next.Z,
                _bounds.MinY + CubeHalfExtent, _bounds.MaxY + CubeHalfExtent);
            next.Y = CubeHalfExtent;
            _cube.Position = next;
        }

        _camera.Position = _cube.Position + CameraOffset;
        _camera.LookAt(_cube.Position);
    }

    /// <summary>
    /// The cube's position in whole world units, rounded half away from
    /// zero and clamped to the zone, ready to be written back into the
    /// Location component by the host (ARCH-001 §13 step 6).
    /// </summary>
    /// <summary>Moves the stone box to a whole world position: idle on the
    /// floor, or glued to the player cube while it is carried.</summary>
    public void SetStonePosition(WorldPosition position)
    {
        if (_stone is not null)
            _stone.Position = new Vector3(
                position.X, StoneHalfExtent, position.Y);
    }

    /// <summary>Shows the stone only while its entity is loaded in the active store.</summary>
    public void SetStoneVisible(bool visible)
    {
        if (_stone is not null)
            _stone.Visible = visible;
    }

    /// <summary>Albedo of the carried box, from the stone definition of
    /// the loaded prehistoric document.</summary>
    public void SetStoneColor(Color color)
    {
        if (_stone?.Mesh is BoxMesh mesh
            && mesh.Material is StandardMaterial3D material)
            material.AlbedoColor = color;
    }

    /// <summary>
    /// Mirrors the wandering NPCs without changing their world positions. Near
    /// NPCs use a box; distant NPCs use a flat plane to reduce rendered work.
    /// The detail radius is presentation-only and never selects simulation state.
    /// </summary>
    public void SetNpcs(
        IReadOnlyList<WorldPosition> positions,
        long detailRadiusCells,
        bool lodEnabled,
        WorldPosition? focusOverride = null)
    {
        var created = 0;
        while (_npcMeshes.Count < positions.Count)
        {
            var visual = MakeNpcVisual();
            AddChild(visual.Node);
            _npcMeshes.Add(visual);
            created++;
        }

        if (created > 0)
            GD.Print($"[Libert] pnj en 3D : {positions.Count} PNJ");

        var focus = focusOverride
            ?? (_cube is null ? (WorldPosition?)null : GetWorldPosition());
        for (var i = 0; i < _npcMeshes.Count; i++)
        {
            var visual = _npcMeshes[i];
            visual.Node.Visible = i < positions.Count;
            if (!visual.Node.Visible)
                continue;

            var position = positions[i];
            var detail = lodEnabled
                ? PresentationDetailRules.For(focus, position, detailRadiusCells)
                : PresentationDetail.Detailed;
            var detailed = detail == PresentationDetail.Detailed;
            if (visual.IsDetailed != detailed)
            {
                visual.Node.Mesh = detailed
                    ? visual.DetailedMesh
                    : visual.SimpleMesh;
                visual.IsDetailed = detailed;
            }
            visual.Node.Position = new Vector3(
                position.X,
                detailed ? NpcHalfExtent : NpcSimpleHeight,
                position.Y);
        }
    }

    public int VisibleNpcCount => _npcMeshes.Count(visual => visual.Node.Visible);

    public int DetailedNpcCount => _npcMeshes.Count(
        visual => visual.Node.Visible && visual.IsDetailed);

    private NpcVisual MakeNpcVisual()
    {
        _npcMaterial ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.45f, 0.85f, 0.55f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };
        _npcDetailedMesh ??= new BoxMesh
        {
            Size = new Vector3(0.9f, 1f, 0.9f),
            Material = _npcMaterial
        };
        // PlaneMesh is aligned on X/Z by default, so the simple representation
        // stays on the room floor rather than becoming a vertical billboard.
        _npcSimpleMesh ??= new PlaneMesh
        {
            Size = new Vector2(0.9f, 0.9f),
            Material = _npcMaterial
        };
        var node = new MeshInstance3D
        {
            Mesh = _npcDetailedMesh,
            Position = Vector3.Zero
        };
        return new NpcVisual(node, _npcDetailedMesh, _npcSimpleMesh);
    }

    /// <summary>Recolors the player cube from the shared appearance: the
    /// room shows the same outfit as the 2D square (one state, two views).</summary>
    public void SetAvatarColor(Color color)
    {
        if (_cube?.Mesh is BoxMesh mesh
            && mesh.Material is StandardMaterial3D material)
            material.AlbedoColor = color;
    }

    public WorldPosition GetWorldPosition()
    {
        if (_cube is null)
            return _start;

        var x = Math.Clamp(
            (long)Math.Round(_cube.Position.X, MidpointRounding.AwayFromZero),
            _bounds.MinX, _bounds.MaxX);
        var y = Math.Clamp(
            (long)Math.Round(_cube.Position.Z, MidpointRounding.AwayFromZero),
            _bounds.MinY, _bounds.MaxY);
        return new WorldPosition(x, y);
    }

    private static MeshInstance3D MakeBox(Vector3 size, Vector3 position, Color color)
    {
        var mesh = new BoxMesh { Size = size };
        mesh.Material = new StandardMaterial3D
        {
            AlbedoColor = color,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };
        return new MeshInstance3D { Mesh = mesh, Position = position };
    }
}
