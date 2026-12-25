#!/usr/bin/env python3
"""Extract CHAR-001 workshop sprites and build a versioned manifest.

Reads the single-file workshop HTML, decodes the embedded WebP sprites
from its DONNEES object, writes one file per (body, layer) and emits a
JSON manifest with relative paths, byte sizes and SHA-256 hashes.

Both the manifest and the sprites are committed, so that a clone runs
without any generation step. Regenerating is a maintenance act: run the
script, then commit the result. The manifest carries the SHA-256 of every
file and Char001AssetsTests checks the pair in both directions, so an
orphan left by a previous run or a file edited by hand is caught.

Nothing is written to the repository unless the caller asks for it with
--out or --manifest.

Usage (from the repository root):

    python3 tools/extract_char001.py \\
        --html CHAR-001_Atelier_Personnage.html \\
        --out assets/characters/CHAR-001

On Windows, --out may point outside the repository, for example:

    python tools\\extract_char001.py --html ... --out ..\\Production_Artistique\\assets\\characters\\CHAR-001

Layer names containing ':' (the workshop "ombre:corps" shadow layers)
are written with '_' instead, so the output works on Windows too.
The manifest always uses forward slashes.
"""

import argparse
import base64
import hashlib
import json
import re
import sys
from collections import defaultdict
from datetime import date
from pathlib import Path

WEBP_PREFIX = "data:image/webp;base64,"
SAFE_NAME = re.compile(r"^[a-z0-9_-]+$")


def fail(message):
    print(f"extract_char001: {message}", file=sys.stderr)
    raise SystemExit(1)


def load_donnees(html_path):
    """Returns the workshop DONNEES object from the HTML file."""
    try:
        text = html_path.read_text(encoding="utf-8")
    except OSError as exc:
        fail(f"cannot read {html_path}: {exc}")
    for line in text.splitlines():
        if line.startswith("const DONNEES = "):
            payload = line[len("const DONNEES = "):].strip()
            if payload.endswith(";"):
                payload = payload[:-1]
            try:
                data = json.loads(payload)
            except json.JSONDecodeError as exc:
                fail(f"DONNEES is not valid JSON: {exc}")
            if not isinstance(data, dict) or not data:
                fail("DONNEES must be a non-empty object")
            return data
    fail(f"no 'const DONNEES = ' line found in {html_path}")


def safe_name(name, what):
    """Validates a body or layer name and maps ':' to '_'."""
    cleaned = name.replace(":", "_")
    if not SAFE_NAME.match(cleaned):
        fail(f"unsafe {what} name: {name!r}")
    return cleaned


def decode_sprite(value, body, layer):
    """Decodes one data URI and checks the WebP magic bytes."""
    if not isinstance(value, str) or not value.startswith(WEBP_PREFIX):
        fail(f"{body}/{layer}: expected a data:image/webp;base64 URI")
    try:
        raw = base64.b64decode(value[len(WEBP_PREFIX):], validate=True)
    except ValueError as exc:
        fail(f"{body}/{layer}: invalid base64: {exc}")
    if len(raw) < 12 or raw[0:4] != b"RIFF" or raw[8:12] != b"WEBP":
        fail(f"{body}/{layer}: decoded bytes are not a WebP file")
    return raw


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--html", required=True, type=Path,
                        help="single-file CHAR-001 workshop HTML")
    parser.add_argument("--out", required=True, type=Path,
                        help="directory receiving sprites/ and donnees.json")
    parser.add_argument("--manifest", type=Path, default=None,
                        help="manifest path (default: <out>/donnees.json)")
    parser.add_argument("--date", default=date.today().isoformat(),
                        help="generation date written in the manifest "
                             "(default: today, ISO format)")
    args = parser.parse_args(argv)

    donnees = load_donnees(args.html)
    manifest_path = args.manifest or (args.out / "donnees.json")
    manifest_path.parent.mkdir(parents=True, exist_ok=True)
    args.out.mkdir(parents=True, exist_ok=True)

    entries = {}
    by_hash = defaultdict(list)
    total_layers = 0

    for body in sorted(donnees):
        layers = donnees[body]
        if not isinstance(layers, dict) or not layers:
            fail(f"{body}: expected a non-empty object of layers")
        for required in ("corps", "yeux"):
            if required not in layers:
                fail(f"{body}: missing required layer {required!r}")

        # The folder and the manifest path use the same cleaned name: a body
        # name that needs rewriting must never end up as one path on disk and
        # another in the manifest.
        folder = safe_name(body, "body")

        manifest_layers = {}
        for layer in sorted(layers):
            raw = decode_sprite(layers[layer], body, layer)
            digest = hashlib.sha256(raw).hexdigest()
            filename = f"{safe_name(layer, 'layer')}.webp"
            target = args.out / "sprites" / folder / filename
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(raw)
            relative = f"sprites/{folder}/{filename}"
            by_hash[digest].append(relative)
            manifest_layers[layer] = {
                "file": relative,
                "bytes": len(raw),
                "sha256": digest,
            }
            total_layers += 1
        entries[body] = {"layers": manifest_layers}

    manifest = {
        "version": 1,
        "source": args.html.name,
        "generated": args.date,
        "sprite_format": "webp",
        "entries": entries,
        "summary": {
            "bodies": len(entries),
            "layers": total_layers,
            "unique_sha256": len(by_hash),
            "duplicates": total_layers - len(by_hash),
        },
    }
    manifest_path.write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )

    print(f"extract_char001: {len(entries)} bodies, {total_layers} layers, "
          f"{len(by_hash)} unique, {total_layers - len(by_hash)} duplicates")
    print(f"extract_char001: sprites in {args.out / 'sprites'}")
    print(f"extract_char001: manifest {manifest_path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
