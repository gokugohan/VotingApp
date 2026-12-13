"""Builds the administrative areas dataset shipped with the application from a MySQL dump of an `area` table.

    python ops/areas/build_areas.py <areas.sql> VotingApp.Application/Geography/Data/tl-areas.json

The dump has one row per area: (id, area_name, area_code, parent_id, area_level, status, created_at, updated_at, deleted_at),
level 1 the country (TLS), 2 municipality (TLS001), 3 administrative post (TLS001001), 4 suco (TLS001001001).
The country row is left out (the app's municipalities have no parent). Municipality names, upper case in the dump, are
replaced by the names the published results use; other names are kept as they are, with SQL escapes removed.
Fails if a code is repeated, a parent is missing, a code does not start with its parent's, or a row is deleted or inactive.
"""
import collections, json, re, sys

MUNICIPALITIES = {
    "TLS001": "Ainaro", "TLS002": "Aileu", "TLS003": "Baucau", "TLS004": "Bobonaro", "TLS005": "Covalima",
    "TLS006": "Dili", "TLS007": "Ermera", "TLS008": "Liquiçá", "TLS009": "Lautém", "TLS010": "Manufahi",
    "TLS011": "Manatuto", "TLS012": "Oe-Cusse Ambeno (RAEOA)", "TLS013": "Viqueque",
}
ROW = re.compile(r"\((\d+), '((?:[^'\\]|\\.|'')*)', '([^']*)', '([^']*)', (\d+), (\d+), '[^']*', '[^']*', (NULL|'[^']*')\)")


def main(source, target):
    text = open(source, encoding="utf-8").read()
    rows = ROW.findall(text)
    if len(rows) != text.count("\n\t("):
        sys.exit(f"parsed {len(rows)} rows but the dump has {text.count(chr(10) + chr(9) + '(')}")
    areas = []
    for _, name, code, parent, level, status, deleted in rows:
        if status != "1" or deleted != "NULL":
            sys.exit(f"{code}: inactive or deleted")
        level = int(level)
        if level == 1:
            continue
        name = re.sub(r"\\(.)", r"\1", name).replace("''", "'").strip()
        if level == 2:
            name = MUNICIPALITIES[code]
        areas.append({"code": code, "name": name, "parent": parent if level > 2 else None, "level": level})

    codes = {a["code"] for a in areas}
    if len(codes) != len(areas):
        sys.exit("repeated codes")
    for a in areas:
        if a["parent"] is not None and (a["parent"] not in codes or not a["code"].startswith(a["parent"])):
            sys.exit(f"{a['code']}: bad parent {a['parent']}")
    if set(MUNICIPALITIES) != {a["code"] for a in areas if a["level"] == 2}:
        sys.exit("municipalities differ from the expected 13")

    counts = collections.Counter(a["level"] for a in areas)
    dataset = {
        "source": "Administrative areas of Timor-Leste (municipality, administrative post, suco), area table export",
        "counts": {"municipalities": counts[2], "administrativePosts": counts[3], "villages": counts[4]},
        "areas": areas,
    }
    with open(target, "w", encoding="utf-8", newline="\n") as f:
        json.dump(dataset, f, ensure_ascii=False, indent=1)
        f.write("\n")
    print(dataset["counts"])


if __name__ == "__main__":
    main(*sys.argv[1:3])
