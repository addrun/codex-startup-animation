"""Inspect uncompressed Starfall film frames. Never changes the artwork or launches an app."""
import argparse
import json
from pathlib import Path

from PIL import Image
import numpy as np


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("frames", type=Path, help="Folder produced by --render")
    parser.add_argument("--tail", type=Path, help="Optional 60 Hz waiting-0000.png ... waiting-0260.png sequence")
    args = parser.parse_args()
    checks = {}

    def check(name, condition):
        checks[name] = bool(condition)
        print(("PASS" if condition else "FAIL") + " " + name)

    def sample(index, area, waiting=False):
        file = (args.tail / f"waiting-{index:04d}.png" if waiting
                else args.frames / f"frame-{index:04d}.png")
        with Image.open(file) as frame:
            if frame.size != (2560, 1440):
                raise ValueError(f"Unexpected frame size at {index}")
            return np.asarray(frame.crop(area).convert("RGB"), dtype=np.int16)

    def iris(index, waiting=False):
        eye = sample(index, (2120, 520, 2440, 710), waiting)
        return int(np.count_nonzero(eye[:, :, 2] - eye[:, :, 0] > 24))

    expected = [f"frame-{i:04d}.png" for i in range(480)]
    check("complete-qhd-frame-sequence", sorted(p.name for p in args.frames.glob("frame-*.png")) == expected)
    # Ignore the opening opacity ramp. Locate the bright core above/below
    # the rail rather than simply comparing consecutive background pixels.
    locations, errors, contrast = [], [], []
    for i in list(range(36, 465, 9)) + [465, 479]:
        target = round(166 + 780 * min(i / 465, 1))
        patch = sample(i, (target - 30, 1358, target + 30, 1374))
        peak = int(patch[:, 18:42, 0].sum(axis=0).argmax()) - 12
        locations.append(target + peak)
        errors.append(abs(peak))
        contrast.append(float(patch[7:9, 8:12, 1].mean() - patch[7:9, 55:59, 1].mean()))
    check("intro-rail-monotonic", min(np.diff(locations)) >= -1 and max(errors) <= 2)
    check("intro-rail-lit-and-complete", min(contrast) > 100 and abs(locations[-1] - 946) <= 1)
    opening = [iris(i) for i in (207, 230, 239, 248, 257, 266, 275, 284, 293)]
    check("graduated-eye-opening", opening[0] < 100 and opening[-1] > 6000
          and min(np.diff(opening)) >= -100 and max(np.diff(opening)) < 2500)
    # Follow the core in two distinct positions along each visible path.
    meteor_samples = []
    for start, duration, x, y, dx, dy in [(1.43, 1.52, 622, 25, 422, 164),
                                         (4.84, 1.29, 629, 429, 332, 145),
                                         (5.89, 1.64, 665, 22, 500, 183),
                                         (6.31, 1.39, 673, 84, 339, 123)]:
        for phase in (0.36, 0.59):
            i = round(60 * (start + duration * phase))
            p = (i / 60 - start) / duration
            u = p * (1.08 - 0.08 * p)
            a, b = round(2 * (x - dx * u)), round(2 * (y + dy * u))
            meteor_samples.append(int(sample(i, (a - 6, b - 6, a + 6, b + 6))[:, :, 1].max()))
    check("four-moving-meteor-cores", min(meteor_samples) >= 150)
    check("no-encoded-black-hold", min(iris(i) for i in range(465, 480)) > 6000)
    if args.tail:
        pose = (0, 0, 2560, 1440)
        delta = np.abs(sample(465, pose) - sample(0, pose, True))
        check("tail-frame-matches-handoff", delta.mean() < 0.5 and delta.max() <= 5)
        check("blink-and-reopen", iris(236, True) > 6000 and iris(248, True) < 100
              and iris(260, True) > 6000)
    summary = {"passed": all(checks.values()), "checks": checks, "progressSamples": len(locations),
               "maxProgressErrorPixels": max(errors), "irisSamples": opening,
               "meteorCoreSamples": meteor_samples}
    (args.frames / "starfall-checks.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")
    return 0 if summary["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
