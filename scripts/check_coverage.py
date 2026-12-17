#!/usr/bin/env python3
"""Fails when the line coverage in the Cobertura files is below the minimum.

Usage: python3 scripts/check_coverage.py <folder with coverage.cobertura.xml files> <minimum percent>
"""
import pathlib
import sys
import xml.etree.ElementTree as ET


def main() -> int:
    folder = pathlib.Path(sys.argv[1])
    minimum = float(sys.argv[2])
    files = sorted(folder.rglob("coverage.cobertura.xml"))
    if not files:
        print(f"No coverage.cobertura.xml was found under {folder}")
        return 1

    # One entry per (assembly, file, line number); the best hit count wins if a line appears several times.
    hits: dict[tuple[str, str, int], int] = {}
    for path in files:
        for package in ET.parse(path).getroot().iter("package"):
            assembly = package.get("name", "other")
            for cls in package.iter("class"):
                filename = cls.get("filename", "")
                for line in cls.iter("line"):
                    key = (assembly, filename, int(line.get("number", "0")))
                    hits[key] = max(hits.get(key, 0), int(line.get("hits", "0")))

    per_assembly: dict[str, list[int]] = {}
    for (assembly, _, _), count in hits.items():
        total = per_assembly.setdefault(assembly, [0, 0])
        total[1] += 1
        total[0] += 1 if count > 0 else 0

    for name, (covered, total) in sorted(per_assembly.items()):
        print(f"  {name:<28} {covered:>5}/{total:<5} lines  {100 * covered / total:6.1f}%")

    covered = sum(1 for count in hits.values() if count > 0)
    total = len(hits)
    percent = 100 * covered / total if total else 0.0
    print(f"Line coverage on domain logic: {percent:.1f}% ({covered}/{total} lines), minimum {minimum:.0f}%")
    return 0 if percent >= minimum else 1


if __name__ == "__main__":
    sys.exit(main())
