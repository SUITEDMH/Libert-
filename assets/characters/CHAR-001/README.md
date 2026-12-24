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
