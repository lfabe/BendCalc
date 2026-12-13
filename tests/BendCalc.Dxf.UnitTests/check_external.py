"""Independent DX-6 checks. Run with ezdxf after the .NET test executable's --emit.

This script reads test output only. It is not part of the .NET build or the application.
"""

from collections import Counter
from hashlib import sha256
from math import dist, isclose, pi, radians
from pathlib import Path

import ezdxf


DIRECTORY = Path(__file__).resolve().parent / "bin" / "Release" / "net10.0" / "external-reader"


def require(ok, label):
    if not ok:
        raise ValueError(label)


def near(a, b):
    require(isclose(a, b, rel_tol=0, abs_tol=1e-8), f"{a!r} != {b!r}")


def point(p, expected):
    near(dist(tuple(p), (*expected, 0.0)), 0.0)


def line(e, start, end):
    require(e.dxftype() == "LINE", "Expected a straight line")
    point(e.dxf.start, start)
    point(e.dxf.end, end)


def sweep(e):
    return radians((e.dxf.end_angle - e.dxf.start_angle) % 360) * e.dxf.extrusion.z


def arc(e, start, end, center, radius, turn):
    require(e.dxftype() == "ARC", "Expected an analytic arc")
    point(e.start_point, start)
    point(e.end_point, end)
    point(e.ocs().to_wcs(e.dxf.center), center)
    near(e.dxf.radius, radius)
    near(sweep(e), turn)


def length(edges):
    return sum(
        dist(tuple(e.dxf.start), tuple(e.dxf.end))
        if e.dxftype() == "LINE" else abs(sweep(e)) * e.dxf.radius
        for e in edges
    )


def read(name, expected_counts):
    path = DIRECTORY / (name + ".dxf")
    initial = sha256(path.read_bytes()).digest()
    drawing = ezdxf.readfile(path)
    require(drawing.dxfversion == "AC1015" and drawing.units == 4, f"{name}: version or mm")
    audit = drawing.audit()
    require(not audit.errors and not audit.fixes, f"{name}: repairs/errors: {audit.fixes}, {audit.errors}")
    entities = list(drawing.modelspace())
    require(Counter(e.dxf.layer for e in entities) == expected_counts, f"{name}: wrong layers")
    require(not list(drawing.paperspace()), f"{name}: unintended paper space objects")
    require(initial == sha256(path.read_bytes()).digest(), f"{name}: input changed")
    return {layer: [e for e in entities if e.dxf.layer == layer] for layer in expected_counts}


def check_t03():
    layers = read("T03", {"AXIS": 5, "CONTOUR": 12})
    axis, contour = layers["AXIS"], layers["CONTOUR"]
    for path, radius in [(axis, 6), (contour[:5], 3), (contour[5:10], 9)]:
        x0, x1, y = 6 - radius, 86 + radius, -50 - radius
        line(path[0], (x0, 0), (x0, -50))
        arc(path[1], (x0, -50), (6, y), (6, -50), radius, pi / 2)
        line(path[2], (6, y), (86, y))
        arc(path[3], (86, y), (x1, -50), (86, -50), radius, pi / 2)
        line(path[4], (x1, -50), (x1, 0))
    line(contour[10], (-3, 0), (3, 0))
    line(contour[11], (89, 0), (95, 0))
    near(length(axis), 180 + 6 * pi)
    near(length(contour), 372 + 12 * pi)


def check_t09():
    layers = read("T09", {"AXIS": 1, "CONTOUR": 4})
    axis, contour = layers["AXIS"], layers["CONTOUR"]
    for edge, r in [(axis[0], 20), (contour[0], 23), (contour[1], 17)]:
        arc(edge, (0, r - 20), (-r, -20), (0, -20), r, -1.5 * pi)
    line(contour[2], (0, -3), (0, 3))
    line(contour[3], (-23, -20), (-17, -20))
    near(length(axis), 30 * pi)
    near(length(contour), 12 + 60 * pi)


def check_flat():
    layers = read("SHEET", {"FLAT": 4, "BEND": 1, "AUX": 2})
    width, span = 100, 92 + 1.4 * pi
    vertices = [(0, 0), (span, 0), (span, width), (0, width), (0, 0)]
    for i, edge in enumerate(layers["FLAT"]):
        line(edge, vertices[i], vertices[i + 1])
    near(length(layers["FLAT"]), 2 * (width + span))
    for edge, x in zip(layers["BEND"] + layers["AUX"], [36 + 0.7 * pi, 36, 36 + 1.4 * pi]):
        line(edge, (x, 0), (x, width))


if __name__ == "__main__":
    check_t03()
    check_t09()
    check_flat()
    print(f"DX-6: T03, T09, SHEET passed (ezdxf {ezdxf.__version__}; 0 repairs, 0 errors).")
