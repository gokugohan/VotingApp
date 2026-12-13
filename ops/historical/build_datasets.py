"""
Build the historical results datasets shipped with VotingApp from the CNE sources downloaded to <raw dir>.
Every dataset is checked (rows, columns and national totals must add up) before it is written.

Usage: python -I build_datasets.py <raw dir> <output dir>
"""
import json
import os
import re
import sys

sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from normalize import from_page, from_2023  # noqa: E402

RAW, OUT = sys.argv[1], sys.argv[2]
ARCHIVE = "https://web.archive.org/web/"

# Municipality codes as used by the app's map (VotingApp.Application/Geography MapKeys).
UNIT = {
    "Ainaro": ("TLS001", "Ainaro", "Municipality"), "Aileu": ("TLS002", "Aileu", "Municipality"),
    "Baucau": ("TLS003", "Baucau", "Municipality"), "Bobonaro": ("TLS004", "Bobonaro", "Municipality"),
    "Covalima": ("TLS005", "Covalima", "Municipality"), "Dili": ("TLS006", "Dili", "Municipality"),
    "Ermera": ("TLS007", "Ermera", "Municipality"), "Liquica": ("TLS008", "Liquiçá", "Municipality"),
    "Lautem": ("TLS009", "Lautém", "Municipality"), "Manufahi": ("TLS010", "Manufahi", "Municipality"),
    "Manatuto": ("TLS011", "Manatuto", "Municipality"), "RAEOA": ("TLS012", "Oe-Cusse Ambeno (RAEOA)", "Municipality"),
    "Viqueque": ("TLS013", "Viqueque", "Municipality"),
    # Atauro became a municipality in 2022; the map has no separate shape for it.
    "Atauro": ("ATAURO", "Ataúro", "Municipality"),
    "Australia": ("ABR-AU", "Australia", "Abroad"), "Coreia do Sul": ("ABR-KR", "South Korea", "Abroad"),
    "Portugal": ("ABR-PT", "Portugal", "Abroad"), "Reino Unido": ("ABR-GB", "United Kingdom", "Abroad"),
    "Irlanda do Norte": ("ABR-NI", "Northern Ireland", "Abroad"),
}

# Coalitions that stood in the parliamentary elections, by election, with their member parties as published.
# The 2023 alliances (AD, FAD, PDRT-APMT) were all rejected by the court and did not stand.
WIKI_DE_2018 = "https://de.wikipedia.org/wiki/Parlamentswahlen_in_Osttimor_2018"
COALITIONS = {
    "tl-2017-parliamentary": {
        "BUP": (["PMD", "PLPA", "PDRT"],
                "IRI election observation report, Timor-Leste parliamentary elections of 22 July 2017",
                "https://www.iri.org/wp-content/uploads/2021/12/final_election_observation_report_timor-leste_2017-1.pdf"),
    },
    "tl-2018-parliamentary-early": {
        "AMP": (["CNRT", "PLP", "KHUNTO"],
                "IFES ElectionGuide, Timor-Leste parliamentary election of 12 May 2018",
                "https://www.electionguide.org/elections/id/3059/"),
        "FDD": (["PUDD", "FRENTI-MUDANÇA", "UDT", "PDN"],
                "Wikipedia, Parlamentswahlen in Osttimor 2018 (founded 11 December 2017; IFES lists PUDD, UDT and Frenti-Mudança only)",
                WIKI_DE_2018),
        "MSD": (["CASDT", "PSD", "PST", "PDC"], "Wikipedia, Parlamentswahlen in Osttimor 2018", WIKI_DE_2018),
        "MDN": (["APMT", "PLPA", "MLPM", "UNDERTIM"], "Wikipedia, Parlamentswahlen in Osttimor 2018", WIKI_DE_2018),
    },
}
PARTICLES = {"da", "de", "do", "das", "dos", "e"}


def person(name):
    """'TITO DA COSTA CRISTÓVÃO(Lere Anan Timur)' -> 'Tito da Costa Cristóvão (Lere Anan Timur)'"""
    name = re.sub(r"\s*\(", " (", name.strip())
    words = []
    for w in name.split():
        lw = w.lower()
        if lw in PARTICLES and words:
            words.append(lw)
        else:
            words.append("-".join(p[:1].upper() + p[1:].lower() if p[:1] != "(" else "(" + p[1:2].upper() + p[2:].lower()
                                  for p in w.split("-")))
    return " ".join(words)


def party_name(acronym):
    return "FRENTI-MUDANÇA" if acronym.startswith("FRENTI-MUDAN") else acronym  # repairs a broken character in the source


def units_from(data, unit_status=None, centres=None):
    units = []
    for i, u in enumerate(data["units"]):
        code, name, kind = UNIT[u]
        votes = {str(c["ballot"]): c["votes"][u] for c in data["contestants"]}
        unit = {"code": code, "name": name, "kind": kind, "sortOrder": i + 1, "votes": votes}
        st = (unit_status or {}).get(u)
        if st:
            unit.update({"registered": st["registered"], "votesCast": st["votesCast"], "blank": st["blank"],
                         "invalid": st["invalid"], "rejected": st["rejected"], "abandoned": st["abandoned"]})
            if "pollingStations" in st:
                unit["pollingStations"] = st["pollingStations"]
        if centres and u in centres:
            unit["pollingCentres"] = centres[u]
        units.append(unit)
    return units


def national_unit(n, centres_key="pollingCentres"):
    unit = {"code": "TL", "name": "Timor-Leste", "kind": "National", "sortOrder": 0,
            "registered": n["registered"], "votesCast": n["votesCast"], "blank": n["blank"], "invalid": n["invalid"],
            "rejected": n["rejected"], "abandoned": n["abandoned"], "votes": {}}
    if n.get("pollingCentres"):
        unit["pollingCentres"] = n["pollingCentres"]
    if n.get("pollingStations"):
        unit["pollingStations"] = n["pollingStations"]
    return unit


def parties(data, key):
    out = []
    for c in sorted(data["contestants"], key=lambda c: c["ballot"]):
        name = party_name(c["name"])
        entry = {"ballot": c["ballot"], "name": name, "acronym": name, "type": "Party", "party": name}
        coalition = COALITIONS.get(key, {}).get(name)
        if coalition:
            members, source, url = coalition
            entry.update({"type": "Coalition", "members": members, "membersSource": source, "membersSourceUrl": url})
        out.append(entry)
    unknown = set(COALITIONS.get(key, {})) - {e["acronym"] for e in out}
    if unknown:
        raise SystemExit(f"{key}: coalitions not on the ballot: {sorted(unknown)}")
    return out


def candidates(data, profiles):
    return [{"ballot": c["ballot"], "name": person(c["name"]), "type": "Candidate",
             "candidate": profiles.get(person(c["name"]), person(c["name"]))}
            for c in sorted(data["contestants"], key=lambda c: c["ballot"])]


CNE_NOTE = ("Figures as published by the National Election Commission (CNE) in its national tabulation, marked "
            "'Resultado Provizoriu'. The final results validated by the court may differ slightly. Results were "
            "published per municipality and per country abroad; polling station results were not published.")
# Same person under the names used in different elections.
PROFILES = {"Francisco Guterres": "Francisco Guterres Lú-Olo", "Francisco Guterres Lú-Olo": "Francisco Guterres Lú-Olo",
            "Ângela Freitas": "Maria Ângela Freitas da Silva", "Maria Ângela Freitas da Silva": "Maria Ângela Freitas da Silva"}


def build():
    d17l = from_page(os.path.join(RAW, "2017l.html"))
    s17 = json.load(open(os.path.join(RAW, "2017status.todos.json"), encoding="utf-8"))
    status17 = {u: {"registered": int(v["totalEleitores"]), "votesCast": int(v["atualEleitores"]), "valid": int(v["atualVV"]),
                    "blank": int(v["atualVB"]), "invalid": int(v["atualVN"]), "rejected": int(v["atualVR"]),
                    "abandoned": int(v["atualVA"])} for u, v in s17.items()}
    d18 = from_page(os.path.join(RAW, "2018.html"))
    d22a = from_page(os.path.join(RAW, "2022r1.html"))
    d22b = from_page(os.path.join(RAW, "2022r2final.html"))
    d23 = from_2023(os.path.join(RAW, "2023data.json"))

    pres2017_votes = [  # Wikipedia, "2017 East Timorese presidential election", results table (Source: CNE)
        ("Francisco Guterres", 295048), ("António da Conceição", 167794), ("José Luís Guterres", 13513),
        ("José Neves", 11663), ("Luís Tilman", 11125), ("Antonio Maher Lopes", 9102), ("Ângela Freitas", 4353),
        ("Amorim Vieira", 4283)]
    pres2017 = {
        "key": "tl-2017-presidential", "name": "Presidential Election 2017", "type": "Presidential", "date": "2017-03-20",
        "rounds": [{
            "number": 1, "date": "2017-03-20",
            "sourceName": "Wikipedia, '2017 East Timorese presidential election', results table (source: CNE)",
            "sourceUrl": "https://en.wikipedia.org/wiki/2017_East_Timorese_presidential_election",
            "sourceNote": ("National totals only: the CNE results per municipality for this election could not be found. "
                           "Blank and invalid votes are published as one figure. The ballot order is not given in the "
                           "source; candidates are listed by votes. A candidate won more than half of the valid votes, "
                           "so there was no second round."),
            "contestants": [{"ballot": i + 1, "name": n, "type": "Candidate", "candidate": PROFILES.get(n, n)}
                            for i, (n, _) in enumerate(pres2017_votes)],
            "units": [{"code": "TL", "name": "Timor-Leste", "kind": "National", "sortOrder": 0, "registered": 743150,
                       "votesCast": 528813, "blankOrInvalid": 11932,
                       "votes": {str(i + 1): v for i, (_, v) in enumerate(pres2017_votes)}}],
        }],
    }

    def cne_round(number, date, data, name, url, units, contestants, note=CNE_NOTE):
        return {"number": number, "date": date, "sourceName": name, "sourceUrl": url, "sourceNote": note,
                "contestants": contestants, "units": [national_unit(data["national"])] + units}

    parl2017 = {
        "key": "tl-2017-parliamentary", "name": "Parliamentary Election 2017", "type": "Parliamentary", "date": "2017-07-22",
        "seats": 65, "thresholdPercent": 4,
        "rounds": [cne_round(1, "2017-07-22", d17l, "CNE, Apuramento Eleisaun Parlamentar 2017, Resultado Provizoriu",
                             ARCHIVE + "20191114010243/http://www.cne.tl/apuramento.2017/public.php",
                             units_from(d17l, status17, d17l["centres"]), parties(d17l, "tl-2017-parliamentary"))],
    }
    parl2018 = {
        "key": "tl-2018-parliamentary-early", "name": "Early Parliamentary Election 2018", "type": "Parliamentary",
        "date": "2018-05-12", "seats": 65, "thresholdPercent": 4,
        "rounds": [cne_round(1, "2018-05-12", d18, "CNE, Apuramento Eleisaun Parlamentar 2018, Resultado Provizoriu",
                             ARCHIVE + "20180527041924/http://www.cne.tl/apuramento.2018/public.php",
                             units_from(d18, None, d18["centres"]), parties(d18, "tl-2018-parliamentary-early"))],
    }
    pres2022 = {
        "key": "tl-2022-presidential", "name": "Presidential Election 2022", "type": "Presidential", "date": "2022-03-19",
        "rounds": [
            cne_round(1, "2022-03-19", d22a, "CNE, Apuramento Eleisaun Presidente Repúblika 2022, Resultado Provizoriu",
                      ARCHIVE + "20220415013039/https://www.cne.tl/apuramento/public.php",
                      units_from(d22a, None, d22a["centres"]), candidates(d22a, PROFILES)),
            cne_round(2, "2022-04-19", d22b, "CNE, Apuramento Eleisaun Presidente Repúblika 2022 (second round), Resultado Provizoriu",
                      ARCHIVE + "20220711141828/https://www.cne.tl/apuramento2022r2/public.php",
                      units_from(d22b, None, d22b["centres"]), candidates(d22b, PROFILES)),
        ],
    }
    n23 = dict(d23["national"])
    parl2023 = {
        "key": "tl-2023-parliamentary", "name": "Parliamentary Election 2023", "type": "Parliamentary", "date": "2023-05-21",
        "seats": 65, "thresholdPercent": 4,
        "rounds": [cne_round(1, "2023-05-21", {"national": n23}, "CNE, Apuramento Eleição Parlamentar 2023 (national tabulation)",
                             ARCHIVE + "20230602092707/https://www.cne.tl/ap2023/",
                             units_from(d23, d23["unitStatus"]), parties(d23, "tl-2023-parliamentary"),
                             note=("Figures as published by the National Election Commission (CNE) in its national "
                                   "tabulation (archived 2 June 2023). The final results validated by the court may differ "
                                   "slightly. Results were published per municipality and per country abroad; polling "
                                   "station results were not published."))],
    }
    return [pres2017, parl2017, parl2018, pres2022, parl2023]


def verify(e):
    problems = []
    for r in e["rounds"]:
        nat = next(u for u in r["units"] if u["kind"] == "National")
        subs = [u for u in r["units"] if u["kind"] != "National"]
        ballots = {str(c["ballot"]) for c in r["contestants"]}
        source = subs if subs else [nat]
        for u in source:
            if set(u["votes"]) != ballots:
                problems.append(f"round {r['number']} {u['code']}: votes for {sorted(u['votes'])} but ballot {sorted(ballots)}")
        valid = sum(v for u in source for v in u["votes"].values())
        other = (nat.get("blank") or 0) + (nat.get("invalid") or 0) + (nat.get("blankOrInvalid") or 0) + \
                (nat.get("rejected") or 0) + (nat.get("abandoned") or 0)
        if valid + other != nat["votesCast"]:
            problems.append(f"round {r['number']}: valid {valid} + other {other} != votes cast {nat['votesCast']}")
        for k in ["registered", "votesCast", "blank", "invalid", "rejected", "abandoned", "pollingStations"]:
            if subs and all(k in u for u in subs) and k in nat and sum(u[k] for u in subs) != nat[k]:
                problems.append(f"round {r['number']}: {k} units {sum(u[k] for u in subs)} != national {nat[k]}")
        # Inconsistencies inside the published figures of one unit are kept as published and stated in the note.
        notes = []
        for u in subs:
            if "votesCast" in u:
                parts = sum(u["votes"].values()) + u["blank"] + u["invalid"] + u["rejected"] + u["abandoned"]
                if parts != u["votesCast"]:
                    notes.append(f"{u['name']}: valid, blank, invalid, rejected and abandoned ballots add up to {parts:,}, "
                                 f"but {u['votesCast']:,} ballots are reported as cast")
        if notes:
            r["sourceNote"] += (" The published figures contain these inconsistencies, kept as published: "
                                + "; ".join(notes) + ". The national totals add up.")
            print("   noted: " + "; ".join(notes))
        print(f"   round {r['number']}: {len(r['contestants'])} contestants, {len(subs)} units, valid {valid:,}")
    return problems


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    failed = False
    for e in build():
        print(f"== {e['key']}")
        problems = verify(e)
        if problems:
            failed = True
            print("   PROBLEMS:\n   " + "\n   ".join(problems))
            continue
        with open(os.path.join(OUT, e["key"] + ".json"), "w", encoding="utf-8", newline="\n") as f:
            json.dump(e, f, ensure_ascii=False, indent=1)
            f.write("\n")
        print("   written")
    sys.exit(1 if failed else 0)
