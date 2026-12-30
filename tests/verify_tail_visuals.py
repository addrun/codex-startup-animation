"""Check owned on-screen tail samples for layered motion, fixed lettering and seams.

Uses Pillow and NumPy only in development. Captures come from
run-tail-screen.ps1; it never captures another application's content.
"""
import argparse
import json
from datetime import datetime, timezone
from pathlib import Path

import numpy as np
from PIL import Image


def read_image(path):
    with Image.open(path) as image:
        return np.asarray(image.convert("RGB"), dtype=np.int16)


def viewport(image, inset=0):
    height, width = image.shape[:2]
    full_width, full_height = width + 2 * inset, height + 2 * inset
    scale = min(full_width / 1280, full_height / 720)
    return scale, (full_width - 1280 * scale) / 2 - inset, (full_height - 720 * scale) / 2 - inset


def crop(image, rectangle, inset=0):
    scale, offset_x, offset_y = viewport(image, inset)
    x, y, width, height = rectangle
    x0 = max(0, round(x * scale + offset_x))
    x1 = min(image.shape[1], round((x + width) * scale + offset_x))
    y0 = max(0, round(y * scale + offset_y))
    y1 = min(image.shape[0], round((y + height) * scale + offset_y))
    if x0 >= x1 or y0 >= y1:
        raise ValueError("Empty region in captured viewport")
    return image[y0:y1, x0:x1]


def different_pixels(first, second, tolerance=0):
    return int(np.count_nonzero(np.max(np.abs(first - second), axis=2) > tolerance))


def edge_position(image, design_y, minimum_x, inset):
    scale, offset_x, offset_y = viewport(image, inset)
    y = round(design_y * scale + offset_y)
    x0 = round(minimum_x * scale + offset_x)
    x1 = round(820 * scale + offset_x)
    # Bright hair against the dark background. Average five rows to keep
    # single-pixel scan lines from changing the measured silhouette.
    values = image[y - 2:y + 3, x0:x1].mean(axis=(0, 2))
    points = np.flatnonzero(values > 94)
    if not len(points):
        raise ValueError("Outer hair silhouette was not found")
    return float((points[0] + x0 - offset_x) / scale)


def seam_score(image, inset=0):
    scale, offset_x, offset_y = viewport(image, inset)
    y0, y1 = round(170 * scale + offset_y), round(640 * scale + offset_y)
    brightness = image[y0:y1].mean(axis=2)
    neighbor = max(1, round(3 * scale))
    results = []
    # This is the reported straight vertical defect, not a general image
    # quality score. The scan straddles its location at multiple resolutions.
    for x in range(round(929 * scale + offset_x), round(933 * scale + offset_x) + 1):
        residual = (brightness[:, x - neighbor] + brightness[:, x + neighbor]) / 2 - brightness[:, x]
        results.append({"column": x, "meanDarkResidual": float(residual.mean()),
                        "darkRowFraction": float(np.mean(residual > 5))})
    worst = max(results, key=lambda value: value["meanDarkResidual"])
    return {"passed": worst["meanDarkResidual"] < 5 and worst["darkRowFraction"] < 0.45,
            "width": image.shape[1], "worst": worst, "columns": results}


def offset(first, sample, rect, inset):
    """Track one landmark by matching a small, textured patch in design units."""
    scale, x0, y0 = viewport(first, inset)
    x, y, width, height = rect
    x, y = round(x * scale + x0), round(y * scale + y0)
    width, height = round(width * scale), round(height * scale)
    stride = max(1, round(2 * scale))
    ref = first[y:y+height:stride, x:x+width:stride, 1].astype(np.float32)
    search = round(10 * scale)
    best = (float("inf"), 0, 0)
    for dy in range(-search, search + 1):
        for dx in range(-search, search + 1):
            patch = sample[y+dy:y+dy+height:stride, x+dx:x+dx+width:stride, 1]
            score = float(np.abs(patch - ref).mean())
            best = min(best, (score, dx, dy))
    return [best[1] / scale, best[2] / scale]


def verify_screen(scenario, inset):
    records = scenario["captured"]
    images = [read_image(Path(record["path"])) for record in records]
    if len(images) < 4 or any(image.shape != images[0].shape for image in images):
        raise ValueError("Need at least four equal-size on-screen samples")
    hair_regions = {"upperHair": (557, 267, 193, 185), "lowerHair": (494, 582, 280, 111),
                    "forelock": (1120, 111, 104, 142), "sideLock": (927, 203, 83, 122),
                    "breathing": (1184, 377, 72, 110)}
    # Sample outside the shooting-star paths. Breathing, glints, the
    # progress rail and the meteor sky have independent motion.
    fixed_regions = {"header": (28, 25, 231, 68), "sky": (27, 529, 165, 66)}
    motion = {}
    for name, rectangle in hair_regions.items():
        samples = [crop(image, rectangle, inset) for image in images]
        changes = [different_pixels(first, second, 2) for first, second in zip(samples, samples[1:])]
        minimum = max(100, samples[0].shape[0] * samples[0].shape[1] * 0.002)
        motion[name] = {"passed": all(change > minimum for change in changes), "pairChangedPixels": changes}
    anchors = {}
    for name, rectangle in fixed_regions.items():
        samples = [crop(image, rectangle, inset) for image in images]
        changes = [different_pixels(samples[0], sample) for sample in samples[1:]]
        # DWM can round individual background channels differently on redraw.
        # Keep raw counts, reject any larger difference or widespread drift.
        max_delta = max(int(np.abs(sample - samples[0]).max()) for sample in samples[1:])
        area = samples[0].shape[0] * samples[0].shape[1]
        anchors[name] = {"passed": max_delta <= 1 and max(changes) <= 0.001 * area,
                         "maxChannelError": max_delta, "changedPixelsFromFirst": changes}
    title = [crop(image, (79, 251, 399, 117), inset).mean(axis=2) > 138 for image in images]
    layout_changes = [int(np.count_nonzero(frame != title[0])) for frame in title[1:]]
    lettering = {"passed": all(n < title[0].size * 0.01 for n in layout_changes),
                 "maskChangedPixels": layout_changes}
    landmarks = {}
    for name, rect in {"horn": (830, 31, 80, 79), "noseAndSmile": (1192, 379, 60, 97),
                       "forelock": (1120, 141, 96, 94)}.items():
        positions = [offset(images[0], image, rect, inset) for image in images]
        movement = np.ptp(positions, axis=0)
        landmarks[name] = {"positions": positions, "excursion": movement.tolist(),
                           "passed": bool(0.5 <= max(movement) <= (12 if name == "forelock" else 8))}
    local_sway = np.array(landmarks["forelock"]["positions"]) - np.array(landmarks["noseAndSmile"]["positions"])
    landmarks["independentHair"] = {"passed": bool(np.ptp(local_sway[:, 0]) >= 1.0),
                                     "relativeMotionX": float(np.ptp(local_sway[:, 0]))}
    excursions = {}
    scale, _, _ = viewport(images[0], inset)
    for name, y, minimum_x, required in [("upperHair", 410, 532, 8), ("lowerHair", 670, 485, 6)]:
        positions = [edge_position(image, y, minimum_x, inset) for image in images]
        distance = max(positions) - min(positions)
        excursions[name] = {"passed": distance >= required, "positionsDesignPixels": positions,
                            "excursionDesignPixels": distance, "excursionScreenPixels": distance * scale}
    seams = [seam_score(image, inset) for image in images]
    passed = (
        lettering["passed"] and all(item["passed"] for item in landmarks.values())
        and all(record["windowOwnedVisible"] for record in records)
        and scenario["activationRequests"] == 0 and scenario["filmTailConfirmed"]
        and all(value["passed"] for value in motion.values())
        and all(value["passed"] for value in anchors.values())
        and all(value["passed"] for value in excursions.values())
        and all(value["passed"] for value in seams)
    )
    return {"mode": scenario["mode"], "passed": passed, "visibleMotion": motion, "fixedAnchors": anchors,
            "landmarks": landmarks, "titleLayout": lettering, "silhouetteExcursions": excursions, "seams": seams, "activationRequests": scenario["activationRequests"]}


def check_handoff(frame, live):
    """Compare uncompressed renders at the same pose, before H.264 conversion."""
    first, second = read_image(frame), read_image(live)
    if first.shape != second.shape:
        raise ValueError("Film and live reference frames must be the same size")
    diff = np.abs(first - second)
    mean = float(diff.mean())
    maximum = int(diff.max())
    return {"passed": mean < 0.5 and maximum <= 5, "meanChannelError": mean,
            "maxChannelError": maximum, "filmFrame": str(frame.resolve())}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("capture_folder", type=Path)
    parser.add_argument("--art-folder", type=Path, required=True)
    parser.add_argument("--baseline", type=Path, help="Optional old 1280x720 frame for comparison")
    parser.add_argument("--film-frame", type=Path, help="Optional uncompressed hold-time frame from --render")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    capture = json.loads((args.capture_folder / "capture.json").read_text(encoding="utf-8-sig"))
    scenarios = [verify_screen(scenario, capture.get("screenInsetPixels", 16)) for scenario in capture["scenarios"]]
    stills = []
    for path in [root / "output/tail-test/waiting-open.png", args.art_folder / "waiting-detail-2k.png"]:
        stills.append({"path": str(path.resolve()), **seam_score(read_image(path))})
    baseline = {"path": str(args.baseline.resolve()), **seam_score(read_image(args.baseline))} if args.baseline else None
    report = {"completedUtc": datetime.now(timezone.utc).isoformat(), "passed": all(s["passed"] for s in scenarios + stills),
              "launcherSha256": capture["launcherSha256"], "screenCapture": str((args.capture_folder / "capture.json").resolve()),
              "scenarios": scenarios, "nativeStillSeams": stills, "oldReferenceSeam": baseline,
              "limits": "Owned animation screen evidence; does not prove a real official-icon cold start or final GPU frame rate."}
    if args.film_frame:
        alignment = check_handoff(args.film_frame, args.art_folder / "waiting-detail-2k.png")
        report["handoffAlignment"] = alignment
        report["passed"] = report["passed"] and alignment["passed"]
        print(f"{'PASS' if alignment['passed'] else 'FAIL'}: hold pose channel error "
              f"mean={alignment['meanChannelError']:.3f}, max={alignment['maxChannelError']}")
    output = args.capture_folder / "visual-results.json"
    output.write_text(json.dumps(report, indent=2), encoding="utf-8")
    for scenario in scenarios:
        excursions = scenario["silhouetteExcursions"]
        fixed_changes = sum(sum(value["changedPixelsFromFirst"]) for value in scenario["fixedAnchors"].values())
        print(f"{'PASS' if scenario['passed'] else 'FAIL'}: {scenario['mode']} screen; "
              f"upper/lower silhouette excursion={excursions['upperHair']['excursionScreenPixels']:.1f}/"
              f"{excursions['lowerHair']['excursionScreenPixels']:.1f} screen pixels; fixed anchor differences={fixed_changes}")
    for still in stills:
        print(f"{'PASS' if still['passed'] else 'FAIL'}: {still['width']}px seam residual={still['worst']['meanDarkResidual']:.3f}")
    if baseline:
        print(f"Old reference: seam residual={baseline['worst']['meanDarkResidual']:.3f}; seam check passed={baseline['passed']}")
    print(output.resolve())
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
