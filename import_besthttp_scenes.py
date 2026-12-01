"""Extract cached episode `.bin` scene files from a BestHTTP `LocalCache/Content` folder or `.zip`."""

from __future__ import annotations

import argparse
import os
import sys
import zipfile
from pathlib import Path

import msgpack


DEFAULT_BESTHTTP = (
    Path(os.environ.get("LOCALAPPDATA", ""))
    .parent
    / "LocalLow"
    / "KMS"
    / "マブラヴ・ガールズガーデン"
    / "com.Tivadar.Best.HTTP.v3"
    / "LocalCache"
    / "Content"
)
DEFAULT_OUT_DIR = Path(r"D:\Visual Novel\Muv Lov\cache\episode_scenes")


def _try_decode(raw: bytes) -> object | None:
    cli_dir = Path(__file__).resolve().parent.parent / "cli-real-account"
    if cli_dir.is_dir() and str(cli_dir) not in sys.path:
        sys.path.insert(0, str(cli_dir))
    try:
        import mlgg_codec  # type: ignore

        return mlgg_codec.decode_msgpack_payload(raw)
    except Exception:
        try:
            return msgpack.unpackb(raw, raw=False, strict_map_key=False)
        except Exception:
            return None


def extract_scene_id(raw: bytes) -> int | None:
    """Return the integer sceneId if `raw` is an episode script MessagePack payload."""
    decoded = _try_decode(raw)
    if not isinstance(decoded, list) or not decoded or len(decoded) == 2:
        return None
    first = decoded[0]
    if not isinstance(first, (list, tuple)) or len(first) < 5:
        return None
    frame_no, scene_id, cfg = first[0], first[1], first[4]
    if not isinstance(frame_no, int) or not isinstance(scene_id, int) or scene_id < 10_000_000:
        return None
    if not isinstance(cfg, str) or not cfg.lstrip().startswith("{"):
        return None
    return scene_id


def iter_cache_blobs(source: Path):
    if source.is_file() and source.suffix.lower() == ".zip":
        with zipfile.ZipFile(source, "r") as zf:
            for name in zf.namelist():
                if name.endswith("content.cache"):
                    yield name, zf.read(name)
        return

    if source.is_dir():
        for path in sorted(source.rglob("content.cache")):
            yield str(path), path.read_bytes()
        return

    raise FileNotFoundError(f"Source not found: {source}")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "source",
        nargs="?",
        default=str(DEFAULT_BESTHTTP),
        help="Path to BestHTTP LocalCache/Content folder or .zip archive",
    )
    parser.add_argument(
        "--out",
        default=str(DEFAULT_OUT_DIR),
        help=f"Output episode_scenes directory (default: {DEFAULT_OUT_DIR})",
    )
    parser.add_argument("--overwrite", action="store_true", help="Overwrite existing .bin files")
    parser.add_argument("--dry-run", action="store_true", help="List found scenes without writing files")
    args = parser.parse_args()

    source = Path(args.source)
    out_dir = Path(args.out)
    if not args.dry_run:
        out_dir.mkdir(parents=True, exist_ok=True)

    found = 0
    written = 0
    skipped = 0
    for label, raw in iter_cache_blobs(source):
        scene_id = extract_scene_id(raw)
        if scene_id is None:
            continue
        found += 1
        dest = out_dir / f"{scene_id}.bin"
        if dest.exists() and not args.overwrite:
            skipped += 1
            continue
        if args.dry_run:
            print(f"[DRY-RUN] {scene_id}.bin ({len(raw)} bytes) <- {label}")
            written += 1
            continue
        tmp = dest.with_suffix(".bin.tmp")
        tmp.write_bytes(raw)
        os.replace(tmp, dest)
        written += 1
        print(f"Extracted {scene_id}.bin ({len(raw)} bytes)")

    print(f"Done: found={found}, written={written}, skipped_existing={skipped}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
