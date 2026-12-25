# CHAR-001

First character of the project: a prehistory human with layer-based
sprites (body, eyes, ochre, garment, hair, beard, necklace, shadows).

## What is committed

- `donnees.json` - versioned manifest of the workshop data. It lists
  every body and layer with its relative sprite path, byte size and
  SHA-256 hash. No base64 payload lives in the repository.
- `sprites/` - the 768 extracted WebP files, one per (body, layer), 26
  body folders. They are committed on purpose: a clone must launch the
  Godot host and show the character without running any generation step.
- The rules behind the layers live in code, not in this folder:
  `src/Libert.Characters/WorkshopAppearance.cs` re-implements the
  workshop composition rules and bridges a workshop state to the
  `Appearance` component.

The manifest is the authority: `Char001AssetsTests` in
`tests/Libert.Characters.Tests/` fails when a file is missing, truncated,
edited by hand or left over from a regeneration that was never committed.

## How the sprites are produced

They come from the single-file workshop HTML, through the extractor:

```bash
python3 tools/extract_char001.py \
    --html CHAR-001_Atelier_Personnage.html \
    --out assets/characters/CHAR-001
```

Then commit the result. The script writes one file per (body, layer)
under `sprites/`. Layer names containing a colon (the workshop shadow
layers, such as `ombre:corps`) keep the colon in the manifest key and are
written with an underscore on disk, so the tree works on Windows too. The
manifest always uses forward slashes.

Regeneration is a maintenance act, not a build step: the manifest date
and version record when the set was produced. A future character with a
much larger sprite set is the moment to move this folder to Git LFS
(ADR-0001, P7); at 15 MB of small static files, plain Git is the simpler
choice.

## How the Godot host reads it

`godot/WorkshopSpriteSet.cs` looks for `donnees.json` and for a
`sprites/` folder in this order: a path given by the
`LIBERT_CHAR001_SPRITES` environment variable, then this folder, then the
art folder kept beside the repository
(`Production_Artistique/assets/characters/CHAR-001`). The manifest and
the sprites may live in different places, which lets a designer iterate
on images without touching the repository.

Manifest paths are relative to the `sprites/` folder and the manifest
version is checked: a version this host does not know is refused rather
than guessed. When either piece is missing, the host logs why and keeps
its placeholder square, so a broken install still runs.
