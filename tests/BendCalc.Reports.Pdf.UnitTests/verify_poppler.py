"""Independent acceptance check. Run on --samples output with Python 3 + Poppler tools."""
from pathlib import Path
import os
import re
import subprocess
import sys
from xml.etree import ElementTree


def require(condition, message):
    if not condition:
        raise ValueError(message)


def read(command, *args):
    result = subprocess.run(
        [command, *args], check=True, capture_output=True,
        env={**os.environ, "LC_ALL": "C", "LANG": "C"},
    )
    require(not result.stderr, result.stderr.decode("utf-8", errors="replace"))
    return result.stdout.decode("utf-8")


def check_bracket_vectors(path, page):
    """Catch empty/raster sketches and leaders crossing the value at a shared label anchor."""
    words = page.findall(".//{*}word")
    top = next(float(w.get("yMax")) for w in words if w.text == "Эскиз")
    bottom = next(float(w.get("yMin")) for w in words if w.text == "Размеры")
    labels = [(w.text, *(float(w.get(c)) for c in ("xMin", "yMin", "xMax", "yMax"))) for w in words
              if top < float(w.get("yMin")) < bottom]
    svg = ElementTree.fromstring(read("pdftocairo", "-svg", "-f", "1", "-l", "1", str(path), "-"))
    strokes = [p for p in svg.findall(".//{*}path") if p.get("stroke-width")]
    require(sum(" C " in p.get("d") for p in strokes) >= 2, "Expected two vector bends")
    require(sum(bool(p.get("stroke-dasharray")) for p in strokes) >= 5, "Expected five centre-line segments")
    for stroke in strokes:
        tokens = stroke.get("d").split()
        if len(tokens) != 6 or tokens[0] != "M" or tokens[3] != "L":
            continue
        matrix = stroke.get("transform", "matrix(1,0,0,1,0,0)").removeprefix("matrix(").removesuffix(")")
        a, b, c, d, e, f = map(float, re.split("[, ]+", matrix))
        x0, y0, x1, y1 = map(float, (tokens[1], tokens[2], tokens[4], tokens[5]))
        for step in range(101):
            x, y = x0 + (x1-x0)*step/100, y0 + (y1-y0)*step/100
            u, v = a*x + c*y + e, b*x + d*y + f
            for label, left, high, right, low in labels:
                require(not (left < u < right and high < v < low), f"Sketch stroke crosses text {label!r}")


def verify(path, status, values):
    info = read("pdfinfo", str(path))
    page_count = int(re.search(r"^Pages:\s+(\d+)", info, re.M)[1])
    require("(A4)" in info, f"{path}: page is not A4")
    require("Encrypted:       no" in info, f"{path}: unexpected encryption")
    fonts = read("pdffonts", str(path)).splitlines()[2:]
    require(len(fonts) >= 2, f"{path}: missing fonts")
    for face in fonts:
        require("NotoSans" in face.replace(" ", "") and "TrueType" in face and re.search(r"yes\s+(?:yes|no)\s+yes", face), face)
    require(len(read("pdfimages", "-list", str(path)).splitlines()) == 2, "Raster image instead of vector sketch")
    pages = read("pdftotext", "-layout", "-enc", "UTF-8", str(path), "-").strip("\f").split("\f")
    require(len(pages) == page_count, str(path))
    for index, page in enumerate(pages, 1):
        text = " ".join(page.split())
        require(status in text, f"{path}, p.{index}: status missing")
        require(f"{index} / {page_count}" in text, f"{path}, p.{index}: pagination missing")
        require("\ufffd" not in text and "\x00" not in text, f"{path}: broken text")
    joined = " ".join(" ".join(pages).split())
    for value in [*values, "Деталь", "Эскиз", "Исходные параметры", "Методика", "Формулы", "Длины",
                  "Масса", "Диагностика", "Реквизиты", "2026-12-13 13:05:42 +03:00", "1.0.0", "Конструктор", "Технолог"]:
        require(value in joined, f"{path}: missing {value}")
    if path.name == "archive.pdf":
        # Poppler collapses spaces between isolated formula glyphs from different font subsets.
        require("√π²≤≥≈∑Δβ↔→−×₁∠ρ⌀°№" in joined.replace(" ", ""), "Missing or reordered mathematical symbols")
        require(re.findall(r"слово([0-9]+)", joined) == [str(i) for i in range(1, 1201)], "Missing or reordered wrapped words")
        require("Б" * 350 + "КОНЕЦОБОЗНАЧЕНИЯ" in re.sub(r"\s+", "", joined), "Long designation truncated")
    if path.name == "layered.pdf":
        require(not any(v in joined for v in ("left/S1", "right/S1", "cap/start", "Проекционный габарит")), "Helper stroke IDs clutter the drawing")
    if path.name == "invalid.pdf":
        require("201,85" not in joined and "0,044516" not in joined, "Stale quantities in diagnostics")
    tree = ElementTree.fromstring(read("pdftotext", "-bbox", "-enc", "UTF-8", str(path), "-"))
    if path.name == "bracket.pdf":
        check_bracket_vectors(path, tree.find(".//{*}page"))
    if path.name == "layered.pdf":
        # The model reserves extra space at the right for a different renderer. Centre on ink.
        first = tree.find(".//{*}page")
        middle = next(w for w in first.findall(".//{*}word") if w.text == "S1")
        offset = (float(middle.get("xMin")) + float(middle.get("xMax")) - float(first.get("width"))) / 2
        require(abs(offset) < 12, "Asymmetric blank space shifts the physical drawing off centre")
    for page in tree.findall(".//{*}page"):
        width, height = float(page.get("width")), float(page.get("height"))
        for word in page.findall(".//{*}word"):
            require(22 < float(word.get("xMin")) <= float(word.get("xMax")) < width-22 and
                    22 < float(word.get("yMin")) <= float(word.get("yMax")) < height-22,
                    f"{path}: {word.text!r} overlaps print margins")
    print(f"PASS {path.name}: {page_count} pages, {len(fonts)} embedded Unicode fonts, printable A4, values and statuses match")


if __name__ == "__main__":
    directory = Path(sys.argv[1])
    verify(directory / "layered.pdf", "Расчёт по данным пользователя", ["S1", "X 60 мм", "Подпись, которая не помещается целиком возле короткого участка, перенесена в легенду."])
    verify(directory / "bracket.pdf", "Расчёт с предупреждениями", [
        "СК.012.003", "Скоба симметричная", "H = 50", "B = 80", "Rвн = 3", "S1", "A2", "S3", "⌀6 мм",
        "2 × 90°", "9π мм²", "18,85 мм", "198,85 мм", "201,85 мм", "0,044516 кг", "7800 кг/м³", "MAT-QA", "BC-011"])
    verify(directory / "invalid.pdf", "Недействительный расчёт. Только диагностика.", ["BC-004", "Недопустимый радиус"])
    verify(directory / "partial.pdf", "Частичный расчёт. Не использовать для раскроя.", ["Контур", "Отметка у границы", "Вторая отметка на той же точке"])
    verify(directory / "archive.pdf", "Архивный результат. Требуется пересчёт.", [
        "Проверка", "Строка после переноса.", "Длинная строка завершена.", "Дуга 270°",
        "=1+2 <b>строка</b> https://example.invalid/"])
