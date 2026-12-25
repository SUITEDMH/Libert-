# CHAR-001

First character of the project: a prehistory human with layer-based
sprites (body, eyes, ochre, garment, hair, beard, necklace, shadows).

## What is committed

- `donnees.json` - versioned manifest of the workshop data. It lists
  every body and layer with its relative sprite path, byte size and
  SHA-256 hash. No base64 payload lives in the repository.
- The rules behind the layers live in code, not in this folder:
  `src/Libert.Characters/WorkshopAppearance.cs` re-implements the
  workshop composition rules and bridges a workshop state to the
  `Appearance` component.

## What is generated

The WebP sprites are generated artifacts. They are gitignored and
regenerated from the single-file workshop HTML with:

```bash
python3 tools/extract_char001.py \
    --html CHAR-001_Atelier_Personnage.html \
    --out assets/characters/CHAR-001
```

On Windows, `--out` may point outside the repository, for example
`..\Production_Artistique\assets\characters\CHAR-001`.

The script writes one file per (body, layer) under `sprites/`. Layer
names containing a colon (the workshop shadow layers, such as
`ombre:corps`) are written with an underscore instead, so the output
works on Windows too. The manifest always uses forward slashes.

If sprites are ever to be tracked by Git, switch this directory to
Git LFS first (ADR-0001, P7) and do not commit raw binary files.

## How the Godot host reads it

`godot/WorkshopSpriteSet.cs` looks for `donnees.json` and for a
`sprites/` folder, here first, then in the art folder kept beside the
repository (`Production_Artistique/assets/characters/CHAR-001`), and
last in a path given by the `LIBERT_CHAR001_SPRITES` environment
variable. The two may live in different places: the manifest is
committed, the sprites are not.

Manifest paths are relative to the `sprites/` folder and the manifest
version is checked: a version this host does not know is refused rather
than guessed. When either piece is missing, the host logs why and keeps
its placeholder square, so a fresh clone still runs without any
generated file.
