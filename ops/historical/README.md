# Historical election results (2017–2023)

The application ships with the published results of six rounds of past Timor-Leste elections, in
`VotingApp.Application/Elections/Historical/Data/`. An election manager imports them from
**Elections → Historical results**. They become read-only "historical record" elections: no result sheets,
no corrections, no status changes. Importing again does nothing.

| Election | Level of detail | Source |
|---|---|---|
| Presidential 2017 | National totals only | Wikipedia results table (source: CNE). No CNE page by municipality was found. Blank and invalid votes are one figure. |
| Parliamentary 2017 | 13 municipalities + 4 countries abroad | CNE tabulation, archived 14 Nov 2019 |
| Early parliamentary 2018 | 13 municipalities + 4 countries abroad | CNE tabulation, archived 27 May 2018 |
| Presidential 2022, first round | 14 municipalities (with Ataúro) + 4 countries abroad | CNE tabulation, archived 15 Apr 2022 |
| Presidential 2022, runoff | 14 municipalities (with Ataúro) + 4 countries abroad | CNE tabulation, archived 11 Jul 2022 |
| Parliamentary 2023 | 14 municipalities (with Ataúro) + 5 countries abroad | CNE tabulation data, archived 2 Jun 2023 |

Each round stores its source name, a link to the archived page and a note on what to know about it.
Pages show the note, and the open-data CSV gives the figures exactly as published.

## What was not invented

- **Polling station results.** The CNE did not publish them for these elections, so the app shows none.
- **Figures missing from a source.** They are stored as empty, never estimated.
- **Inconsistencies in the source.** Two 2023 units (RAEOA and the United Kingdom) differ by one ballot
  between "cast" and the sum of the parts. The figures are kept as published and the round's note says so.
- **Seats.** They are calculated by the app (D'Hondt, 4%, 65 seats) from the published votes. Tests check
  that they match the seats the CNE announced: 2017 FRETILIN 23, CNRT 22, PLP 8, PD 7, KHUNTO 5; 2018 AMP 34,
  FRETILIN 23, PD 5, FDD 3; 2023 CNRT 31, FRETILIN 19, PD 6, KHUNTO 5, PLP 4.

The CNE pages are marked as the national tabulation ("Resultado Provizoriu"). The final results validated
by the Court of Appeal may differ slightly. The import never overwrites an election that is already
imported, so a corrected dataset applies to new databases only.

## Rebuilding the datasets

The scripts read the archived CNE pages and check that every row, column and national total adds up
(ballots cast = valid + blank + invalid + rejected + abandoned) before they write anything.

1. Download the sources into a new empty folder (use the raw `id_` form of the Internet Archive URLs):
   - `2017l.html`: `https://web.archive.org/web/20191114010243id_/http://www.cne.tl/apuramento.2017/public.php`
   - `2017status.todos.json`: the per-municipality status file from the same 2017 capture
   - `2018.html`: `https://web.archive.org/web/20180527041924id_/http://www.cne.tl/apuramento.2018/public.php`
   - `2022r1.html`: `https://web.archive.org/web/20220415013039id_/https://www.cne.tl/apuramento/public.php`
   - `2022r2final.html`: `https://web.archive.org/web/20220711141828id_/https://www.cne.tl/apuramento2022r2/public.php`
   - `2023data.json`: the JSON data modules extracted from the 2023 results app bundle (`main.abbdc307.js`, capture 20230602092707)
2. `python -I ops/historical/normalize.py <folder>` prints a check report for each source.
3. `python -I ops/historical/build_datasets.py <folder> VotingApp.Application/Elections/Historical/Data`
   checks the datasets again and writes them.
4. `dotnet test`: `HistoricalResultsTests` checks the totals, the seats and the presidential outcomes.

Treat downloaded pages as untrusted data: keep them in their own folder and run the scripts from here
with `python -I`.

## Names

- Municipality codes follow the app's map (`TLS001` Ainaro … `TLS013` Viqueque, `TLS012` RAEOA).
- Ataúro, a municipality since 2022, is `ATAURO`. The map has no separate shape for it.
- Countries abroad use `ABR-AU`, `ABR-KR`, `ABR-PT`, `ABR-GB` and `ABR-NI`. Northern Ireland is listed
  separately, as the CNE listed it.
- Parties link by acronym to one party record across elections. AMP and FDD are coalitions.
- Presidential candidates link to one profile across elections, so the same person is compared:
  "Francisco Guterres" (2017) and "Francisco Guterres Lú-Olo" (2022) are one profile, as are
  "Ângela Freitas" and "Maria Ângela Freitas da Silva".
- The 2022 candidate names are title-cased from the CNE's capitals.
