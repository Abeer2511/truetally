# Deviations

Log of places where implementation intentionally deviated from the original planning documents or instructions, with reasons and approvals.

| Date | Task | Original spec / instruction | Actual implementation | Reason & approval |
|---|---|---|---|---|
| 2026-12-07 | S1-01 | `docs/api/openapi.yaml` read as-is by `npm --prefix web run gen:api` | Replaced 12,122 leading non-breaking spaces (`\u00A0`) in `docs/api/openapi.yaml` with ASCII spaces (`0x20`) without changing any contract definitions | `openapi-typescript` / `js-yaml` rejected `\u00A0` as invalid YAML indentation |
| 2026-12-07 | S1-02 | Use `dotnet ef` per `AGENTS.md`; `docs/schema.md` noted triggers in "the first migration" | Added local tool manifest `dotnet-tools.json` pinning `dotnet-ef` `10.0.15`, and created `InitialEmpty` migration in `S1-02` (leaving triggers for `S1-05`) | `dotnet-ef` was not installed globally; `S1-02` required an empty migration round-trip while `S1-04`/`S1-05` add Stage 1 tables and triggers as separate migrations |
| 2026-12-07 | S1-03, S1-04 | `AGENTS.md`: work one task per turn unless asked; `docs/schema.md` sized `entries.kind` `varchar(14)`, `labels.entry_kind` `varchar(14)`, and `counterparty_rules.match_field` `varchar(16)` | Ran `S1-03` and `S1-04` together per explicit user request (`now proceed with s1-03,-04`); widened `entries.kind` and `labels.entry_kind` to `varchar(20)` and `counterparty_rules.match_field` to `varchar(24)` | Allowed enum values `'opening_balance'` (15 chars) and `'descriptor_contains'` (19 chars) exceeded the original column widths and failed SQL Server seed insertion; approved by user on 2026-12-07 |
