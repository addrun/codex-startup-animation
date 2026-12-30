"""Compare matched, lossless Starfall and Pearl renders. Never writes images."""
import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image


# Bounds are in 2560 x 1440 output pixels, excluding the three repainted areas.
PROTECTED = {
    "skyTextAndRail": (0, 0, 950, 1440),
    "fringe": (2010, 30, 2440, 460),
    "eye": (2014, 480, 2390, 702),
    "earring": (1830, 704, 2025, 1003),
    "sideHair": (1090, 430, 1580, 1000),
    "ends": (1060, 1100, 1365, 1440),
}


def pixels(path):
    with Image.open(path) as image:
        if image.size != (2560, 1440):
            raise ValueError(f"Unexpected output size for {path.name}")
        return np.asarray(image.convert("RGB"))


def feature_stats(frame):
    # Match the 7.75s pose. The green channel separates the warm linework
    # from the surrounding skin. These are color checks, not facial detection.
    horn = frame[:143, 1690:1803].astype(float)
    nose = frame[731:828, 2460:].astype(int)
    lips = frame[875:944, 2440:].astype(int)
    collar = frame[1176:1260, 2385:2455]
    sleeve = frame[1310:1435, 1730:1900].astype(int)
    shadow = np.where(nose[:, :, 1] < 200)[1]
    return {
        "hornMedianLuma": round(float(np.median(horn @ [0.2126, 0.7152, 0.0722])), 2),
        "lipRedMinusGreen95": round(float(np.percentile(lips[:, :, 0] - lips[:, :, 1], 95)), 2),
        "noseShadowX": round(float(shadow.mean() + 2460), 2) if shadow.size else 0,
        "noseShadowPixels": int(shadow.size),
        "noseHighlights": int((nose[:, :, 1] >= 240).sum()),
        "collarMedian": int(np.median(collar)),
        "sleeveBlueMinusRed": round(float(np.mean(sleeve[:, :, 2] - sleeve[:, :, 0])), 2),
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("before", type=Path, help="Lossless film from 1912e4a")
    parser.add_argument("after", type=Path, help="Lossless film with the Pearl cels")
    parser.add_argument("--before-tail", type=Path)
    parser.add_argument("--after-tail", type=Path)
    args = parser.parse_args()
    if bool(args.before_tail) != bool(args.after_tail):
        parser.error("Provide both tail sequences or neither.")
    sequences = [("frame", args.before, args.after, 480)]
    if args.before_tail:
        sequences.append(("waiting", args.before_tail, args.after_tail, 375))
    changes = {key: 0 for key in PROTECTED}
    counts = {key: 0 for key in PROTECTED}
    for stem, before, after, frames in sequences:
        for index in range(frames):
            name = f"{stem}-{index:04d}.png"
            a, b = pixels(before / name), pixels(after / name)
            for key, (left, top, right, bottom) in PROTECTED.items():
                # Before materialization the line generator follows the new
                # sleeve. Only the left side is invariant at that stage.
                if stem == "frame" and index < 210 and key != "skyTextAndRail":
                    continue
                counts[key] += 1
                if not np.array_equal(a[top:bottom, left:right], b[top:bottom, left:right]):
                    changes[key] += 1
            if stem == "frame" and index == 465:
                original, pearl = feature_stats(a), feature_stats(b)
        print(f"Compared {frames} matched {stem} pairs", flush=True)
    checks = {key: value == 0 for key, value in changes.items()}
    checks.update({
        "pearlHorn": original["hornMedianLuma"] + 25 < pearl["hornMedianLuma"] < 250,
        "softSmile": pearl["lipRedMinusGreen95"] < original["lipRedMinusGreen95"] - 5,
        "noseRight": original["noseShadowX"] + 10 < pearl["noseShadowX"] < 2558,
        "shortSoftShadow": 0 < pearl["noseShadowPixels"] < original["noseShadowPixels"] / 2,
        "smallHighlight": 0 < pearl["noseHighlights"] < original["noseHighlights"] / 2,
        "pleatedCollar": pearl["collarMedian"] > 180 > original["collarMedian"],
        "navySleeve": pearl["sleeveBlueMinusRed"] > 15 > original["sleeveBlueMinusRed"],
    })
    report = dict(passed=all(checks.values()), checks=checks, comparedFrames=counts,
                  changedFrames=changes, original=original, pearl=pearl)
    (args.after / "pearl-checks.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    for key, value in checks.items():
        print(("PASS " if value else "FAIL ") + key)
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
