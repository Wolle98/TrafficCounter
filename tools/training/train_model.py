r"""Fine-tunes a YOLO model on the labelled training samples and exports it to ONNX (stage 3, ADR-0018, ADR-0039).

Reads the submitted annotations straight from Label Studio's database (read-only, Label Studio may keep running),
builds a YOLO dataset in the private repository and trains on the GPU. Images taken while a hand-counted test
recording ran (recordings with a .gt.csv whose tags contain --test-tag, default "nc400") are left out, so the
regression on those recordings stays a fair test. All views of one sample go to the same split.

    .venv\Scripts\python train_model.py [--name tc-v1] [--base yolo11s.pt] [--epochs 100] [--batch 16]
                                        [--imgsz 640] [--val-share 0.15] [--test-tag nc400]
                                        [--train-recordings 20261111-173000,...] [--lighting Night,Dusk]
                                        [--repeat Night=3,Dusk=3] [--pixel-patches 0.5]
                                        [--motion-blur 0.3] [--noise 0.3] [--dry-run]

--train-recordings takes hand-counted recordings out of the test set, so the samples cut from them are trained on;
the regression on these recordings is then no independent test any more. --lighting keeps only the images taken in
the given lighting (Day, Dusk, Night from sample.json) for a model of its own for that lighting. --repeat puts the
training images of a lighting into the dataset several times, so that it weighs more in a joint model; the
validation images stay single.

Writes datasets/training/<name> (images, labels, data.yaml), the run to models/runs/<name> and the exported model
to models/<name>-640x192.onnx, all in the private repository.
"""

import argparse
import hashlib
import json
import os
import shutil
import sqlite3
from datetime import datetime
from pathlib import Path

from labelstudio_common import CLASSES, private_root
from labelstudio_to_yolo import yolo_lines


def test_windows(root: Path, tag: str, released: set[str] = frozenset()) -> list[tuple[str, datetime, datetime]]:
    """Start and end of the hand-counted recordings used as test set, without the released ones."""
    windows = []
    found = set()
    for gt in sorted((root / "recordings").glob("*.gt.csv")):
        meta = gt.with_name(gt.name.removesuffix(".gt.csv") + ".json")
        if not meta.exists():
            continue
        info = json.loads(meta.read_text(encoding="utf-8-sig"))
        if tag in (info.get("Tags") or []) and info.get("Started") and info.get("Ended"):
            name = meta.name.removesuffix(".mp4.json")
            if name in released:
                found.add(name)
                continue
            windows.append((name, datetime.fromisoformat(info["Started"]), datetime.fromisoformat(info["Ended"])))
    if released - found:
        raise SystemExit(f"--train-recordings: no hand-counted recording tagged {tag}: {', '.join(sorted(released - found))}")
    return windows


def annotations(root: Path) -> list[tuple[dict, dict]]:
    """(task data, latest annotation) of every labelled image: Label Studio and review_samples.py."""
    db = root / "datasets" / "labelstudio" / "data" / "label_studio.sqlite3"
    con = sqlite3.connect(f"file:{db.as_posix()}?mode=ro", uri=True)
    rows = con.execute(
        "select t.id, t.data, c.result, c.updated_at from task t join task_completion c on c.task_id = t.id "
        "where c.was_cancelled = 0 order by c.updated_at").fetchall()
    latest = {}
    for task_id, data, result, _ in rows:
        d = json.loads(data)
        latest[f"{d['sample']}/{d['view']}"] = (d, {"result": json.loads(result)})
    # Labels from review_samples.py (pixel boxes) win over Label Studio for the same image; skipped images are left out.
    review = root / "datasets" / "review" / "labels.json"
    if review.exists():
        for key, label in json.loads(review.read_text(encoding="utf-8")).items():
            sample, view = key.rsplit("/", 1)
            if label.get("status") != "ok":
                latest.pop(key, None)
                continue
            w, h = label["width"], label["height"]
            result = [{"type": "rectanglelabels", "value": {
                "x": 100 * b["x"] / w, "y": 100 * b["y"] / h, "width": 100 * b["w"] / w, "height": 100 * b["h"] / h,
                "rotation": 0, "rectanglelabels": [b["class"]]}} for b in label["boxes"]]
            latest[key] = ({"sample": sample, "view": view}, {"result": result})
    return list(latest.values())


def split_of(sample: str, val_share: float) -> str:
    """Stable split per sample, so entry, line and exit image of one vehicle never end up on both sides."""
    h = int(hashlib.sha1(sample.encode("utf-8")).hexdigest()[:8], 16) / 0xFFFFFFFF
    return "val" if h < val_share else "train"


def build_dataset(root: Path, out: Path, val_share: float, tag: str, released: set[str] = frozenset(),
                  lighting: set[str] = frozenset(), repeat: dict[str, int] | None = None) -> dict:
    windows = test_windows(root, tag, released)
    repeat = repeat or {}
    counts = {"train": 0, "val": 0, "test-excluded": 0, "other-lighting": 0, "missing": 0}
    by_lighting = {"train": {}, "val": {}}
    boxes = {c: 0 for c in CLASSES}
    if out.exists():
        shutil.rmtree(out)
    for split in ("train", "val"):
        (out / "images" / split).mkdir(parents=True)
        (out / "labels" / split).mkdir(parents=True)
    for data, annotation in annotations(root):
        sample_dir = root / "datasets" / "inbox" / data["sample"]
        image = sample_dir / f"{data['view']}.jpg"
        meta = sample_dir / "sample.json"
        if not image.exists() or not meta.exists():
            counts["missing"] += 1
            continue
        info = json.loads(meta.read_text(encoding="utf-8-sig"))
        time = datetime.fromisoformat(info["Time"])
        if any(start <= time <= end for _, start, end in windows):
            counts["test-excluded"] += 1
            continue
        light = info.get("Lighting") or "Unknown"
        if lighting and light not in lighting:
            counts["other-lighting"] += 1
            continue
        split = split_of(data["sample"], val_share)
        lines = yolo_lines(annotation)
        copies = repeat.get(light, 1) if split == "train" else 1
        for copy in range(copies):
            stem = f"{data['sample'].replace('/', '_')}_{data['view']}" + (f"_r{copy + 1}" if copy else "")
            try:
                os.link(image, out / "images" / split / f"{stem}.jpg")
            except OSError:
                shutil.copyfile(image, out / "images" / split / f"{stem}.jpg")
            (out / "labels" / split / f"{stem}.txt").write_text("".join(line + "\n" for line in lines), encoding="utf-8")
        counts[split] += copies
        by_lighting[split][light] = by_lighting[split].get(light, 0) + copies
        for line in lines:
            boxes[CLASSES[int(line.split()[0])]] += copies
    (out / "data.yaml").write_text(
        f"path: {out.as_posix()}\ntrain: images/train\nval: images/val\nnames:\n"
        + "".join(f"  {i}: {name}\n" for i, name in enumerate(CLASSES)), encoding="utf-8")
    print(f"test recordings left out ({tag}): {', '.join(w[0] for w in windows) or 'none'}")
    if released:
        print(f"recordings released for training: {', '.join(sorted(released))}")
    print(f"images: {counts}")
    print(f"lighting: {by_lighting}")
    print(f"boxes: {boxes}")
    return counts


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--name", default="tc-v1")
    parser.add_argument("--base", default="yolo11s.pt", help="pre-trained weights to start from")
    parser.add_argument("--epochs", type=int, default=100)
    parser.add_argument("--batch", type=int, default=16)
    parser.add_argument("--imgsz", type=int, default=640)
    parser.add_argument("--val-share", type=float, default=0.15)
    parser.add_argument("--test-tag", default="nc400", help="recordings with this tag are the test set")
    parser.add_argument("--train-recordings", default="",
                        help="comma-separated hand-counted recordings taken out of the test set (e.g. 20261111-173000)")
    parser.add_argument("--lighting", default="", help="comma-separated lighting to keep (Day, Dusk, Night); default all")
    parser.add_argument("--repeat", default="", help="training images of a lighting several times, e.g. Night=3,Dusk=3")
    parser.add_argument("--pixel-patches", type=float, default=0.0,
                        help="probability of random pixelation patches per training image (pixel_patches.py)")
    parser.add_argument("--motion-blur", type=float, default=0.0,
                        help="probability of horizontal motion blur on the vehicles per training image (camera_effects.py)")
    parser.add_argument("--noise", type=float, default=0.0,
                        help="probability of sensor noise per training image (camera_effects.py)")
    parser.add_argument("--dry-run", action="store_true", help="only build the dataset")
    args = parser.parse_args()

    root = private_root()
    dataset = root / "datasets" / "training" / args.name
    released = {name.strip() for name in args.train_recordings.split(",") if name.strip()}
    lighting = {name.strip() for name in args.lighting.split(",") if name.strip()}
    repeat = {key.strip(): int(value) for key, value in (item.split("=") for item in args.repeat.split(",") if item.strip())}
    build_dataset(root, dataset, args.val_share, args.test_tag, released, lighting, repeat)
    if args.dry_run:
        return

    from ultralytics import YOLO  # imported late: slow, and not needed for --dry-run

    if args.pixel_patches > 0:
        import pixel_patches
        pixel_patches.install(args.pixel_patches)
    if args.motion_blur > 0 or args.noise > 0:
        import camera_effects
        camera_effects.install(args.motion_blur, args.noise)

    runs = root / "models" / "runs"
    model = YOLO(args.base)
    model.train(data=str(dataset / "data.yaml"), epochs=args.epochs, batch=args.batch, imgsz=args.imgsz,
                device=0, project=str(runs), name=args.name, exist_ok=True, patience=30, plots=True)
    best = runs / args.name / "weights" / "best.pt"
    exported = Path(YOLO(str(best)).export(format="onnx", imgsz=(192, 640), opset=17, simplify=True))
    target = root / "models" / f"{args.name}-640x192.onnx"
    shutil.copyfile(exported, target)
    print(f"model: {target}")


if __name__ == "__main__":
    main()
