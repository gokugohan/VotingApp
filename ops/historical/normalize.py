"""
Turn the CNE result pages (2017 parliamentary, 2018, 2022 first round) and the 2023 bundle data into one
normalized structure, and check that every figure adds up. Prints a report; writes <name>.json next to the inputs.
Also imported by build_datasets.py.

Usage: python -I normalize.py <dir>
"""
import json
import os
import re
import sys

sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from tables import tables  # noqa: E402

UNITS = ["Aileu", "Ainaro", "Atauro", "Baucau", "Bobonaro", "Covalima", "Dili", "Ermera", "Lautem", "Liquica",
         "Manatuto", "Manufahi", "RAEOA", "Viqueque"]
ABROAD = {"Australia": "Australia", "Coreia do Sul": "South Korea", "Portugal": "Portugal",
          "Reino Unido": "United Kingdom", "Irlanda do Norte": "Northern Ireland"}


def num(s):
    """'168.480 (29,7%)' -> 168480 ; '843 (100,00%)' -> 843"""
    m = re.match(r"\s*([\d.]+)", s)
    if not m:
        raise ValueError(f"not a number: {s!r}")
    return int(m.group(1).replace(".", ""))


def read_page(path):
    import gzip
    raw = open(path, "rb").read()
    if raw[:2] == b"\x1f\x8b":
        raw = gzip.decompress(raw)
    try:
        return raw.decode("utf-8")
    except UnicodeDecodeError:
        return raw.decode("cp1252")


def status_value(rows, *labels):
    """Value of the first status row whose first cell starts with one of the labels."""
    for r in rows:
        if r and any(r[0].startswith(l) for l in labels):
            return num(r[-1])
    return None


def from_page(path):
    t = list(tables(read_page(path)))
    status = next(x for x in t if any(r and r[0].startswith("Progresu") for r in x) or
                  any(r and r[0].startswith("Sentro de Votasaun") for r in x))
    muni = next(x for x in t if x and x[0][0].startswith("Resultado x Munisipio"))

    header_row = next(r for r in muni if r and r[0] == "" and "Aileu" in r)
    # Header cells hold "Australia | Austrália | Australia" variants in separate cells: keep the known unit names,
    # in order, plus Total. Bilingual pages repeat names; take first occurrence of each.
    names = []
    for c in header_row[1:]:
        key = c
        if key in UNITS or key in ABROAD or key == "Total":
            if key not in names:
                names.append(key)
    contestants = []
    totals_row = None
    centres_row = None
    for r in muni:
        if re.match(r"^\d+ - ", r[0] or ""):
            values = [num(v) for v in r[1:]]
            if len(values) != len(names):
                raise ValueError(f"{path}: row {r[0]} has {len(values)} values for {len(names)} columns")
            pos, name = r[0].split(" - ", 1)
            contestants.append({"ballot": int(pos), "name": name, "votes": dict(zip(names, values))})
        elif r[0] == "Total":
            totals_row = dict(zip(names, [num(v) for v in r[1:]]))
        elif r[0].startswith("Progresu"):
            centres_row = r[-len(names):]
    national = {
        "registered": status_value(status, "Total eleitor rejista", "Total rejista"),
        "votesCast": status_value(status, "Votos hotu", "Hotu"),
        "valid": status_value(status, "Votos validos", "Validos"),
        "blank": status_value(status, "Votos mamuk", "Mamuk", "Branku"),
        "invalid": status_value(status, "Votos nulos", "Nulos"),
        "rejected": status_value(status, "Votos rejeitados", "Rejeitados"),
        "abandoned": status_value(status, "Votos abandonados", "Abandonados"),
        "pollingCentres": status_value(status, "Total"),
    }
    centres = {n: int(c.split("/")[1]) for n, c in zip(names, centres_row)} if centres_row else {}
    return {"national": national, "units": [n for n in names if n != "Total"], "contestants": contestants,
            "unitTotals": totals_row, "centres": centres}


def from_2023(path):
    d = json.load(open(path, encoding="utf-8"))
    status = d["status.todos.json"]
    nat = d["status.nasional.json"]
    contestants = []
    for key, per_unit in d["votos.candidatoMunisipio.json"].items():
        label = key.split(":")[0]
        pos, name = label.split(" - ", 1)
        contestants.append({"ballot": int(pos), "name": name, "votes": {u: int(v) for u, v in per_unit.items()}})
    units = list(contestants[0]["votes"].keys())
    unit_status = {}
    for u in units:
        s = status.get(u) or d.get(f"status.{u}.json")
        if s:
            unit_status[u] = {"registered": int(s["totalEleitores"]), "votesCast": int(s["atualEleitores"]),
                              "valid": int(s["atualVV"]), "blank": int(s["atualVB"]), "invalid": int(s["atualVN"]),
                              "rejected": int(s["atualVR"]), "abandoned": int(s["atualVA"]),
                              "pollingStations": int(s["totalEstacao"])}
    national = {"registered": int(nat["totalEleitores"]), "votesCast": int(nat["atualEleitores"]),
                "valid": int(nat["atualVV"]), "blank": int(nat["atualVB"]), "invalid": int(nat["atualVN"]),
                "rejected": int(nat["atualVR"]), "abandoned": int(nat["atualVA"]),
                "pollingStations": int(nat["totalEstacao"])}
    return {"national": national, "units": units, "contestants": contestants, "unitStatus": unit_status}


def check(name, data):
    problems = []
    units = data["units"]
    for c in data["contestants"]:
        s = sum(c["votes"][u] for u in units)
        if "Total" in c["votes"] and s != c["votes"]["Total"]:
            problems.append(f"{c['name']}: units sum {s} != row total {c['votes']['Total']}")
    if data.get("unitTotals"):
        for u in units + ["Total"]:
            s = sum(c["votes"][u] for c in data["contestants"])
            if s != data["unitTotals"][u]:
                problems.append(f"column {u}: sum {s} != total row {data['unitTotals'][u]}")
    grand = sum(c["votes"][u] for c in data["contestants"] for u in units)
    n = data["national"]
    if grand != n["valid"]:
        problems.append(f"sum of all votes {grand} != national valid {n['valid']}")
    # Ballots cast = valid + blank + invalid + rejected + abandoned.
    parts = n["valid"] + n["blank"] + n["invalid"] + (n["rejected"] or 0) + (n["abandoned"] or 0)
    if parts != n["votesCast"]:
        problems.append(f"valid+blank+invalid+rejected+abandoned {parts} != votes cast {n['votesCast']}")
    if data.get("unitStatus"):
        for k in ["registered", "votesCast", "valid", "blank", "invalid", "rejected", "pollingStations"]:
            s = sum(v[k] for v in data["unitStatus"].values())
            if s != n[k]:
                problems.append(f"status {k}: units sum {s} != national {n[k]}")
        for u, st in data["unitStatus"].items():
            v = sum(c["votes"][u] for c in data["contestants"])
            if v != st["valid"]:
                problems.append(f"{u}: votes {v} != unit valid {st['valid']}")
    print(f"== {name}: {len(data['contestants'])} contestants, {len(units)} units, valid {n['valid']:,}, "
          f"cast {n['votesCast']:,}, registered {n['registered']:,}")
    print("   " + ("all checks pass" if not problems else "\n   ".join(problems)))


if __name__ == "__main__":
    d = sys.argv[1]
    out = {}
    for name, fn in [("2017l", from_page), ("2018", from_page), ("2022r1", from_page), ("2022r2final", from_page)]:
        out[name] = fn(os.path.join(d, name + ".html"))
    out["2023"] = from_2023(os.path.join(d, "2023data.json"))
    for name, data in out.items():
        check(name, data)
        json.dump(data, open(os.path.join(d, name + ".json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
