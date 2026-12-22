"""Local CDSL/NSDL CAS bridge for TrueTally (D-018, D-042, D-063).

Reads JSON {"path": "<unlocked pdf path>"} from stdin, calls casparser.read_cas_pdf
with an empty password (passwords are removed locally before upload), strips all
personal/identity fields, and writes sanitized holdings JSON to stdout.
Never calls casparser-isin --update or makes any network request.
"""

from __future__ import annotations

import json
import os
import sys


def _to_plain_dict(obj):
    if hasattr(obj, "model_dump"):
        return obj.model_dump(mode="json", by_alias=True)
    if hasattr(obj, "dict"):
        return obj.dict()
    if isinstance(obj, dict):
        return obj
    raise TypeError("unsupported_cas_output")


def _strip_pii(data: dict) -> dict:
    period = data.get("statement_period") or {}
    period_from = period.get("from") or period.get("from_")
    period_to = period.get("to")

    clean_accounts = []
    for acc in data.get("accounts") or []:
        if not isinstance(acc, dict):
            continue

        equities = [
            {
                "isin": row.get("isin"),
                "symbol": row.get("symbol"),
                "exchange": row.get("exchange"),
                "name": row.get("name"),
                "num_shares": row.get("num_shares"),
                "price": row.get("price"),
                "value": row.get("value"),
            }
            for row in (acc.get("equities") or [])
            if isinstance(row, dict)
        ]

        mutual_funds = [
            {
                "isin": row.get("isin"),
                "amfi": row.get("amfi"),
                "name": row.get("name"),
                "type": row.get("type"),
                "balance": row.get("balance"),
                "avg_cost": row.get("avg_cost"),
                "total_cost": row.get("total_cost"),
                "nav": row.get("nav"),
                "value": row.get("value"),
                "pnl": row.get("pnl"),
            }
            for row in (acc.get("mutual_funds") or [])
            if isinstance(row, dict)
        ]

        bonds = [
            {
                "isin": row.get("isin"),
                "name": row.get("name"),
                "num_bonds": row.get("num_bonds"),
                "face_value": row.get("face_value"),
                "market_price": row.get("market_price"),
                "value": row.get("value"),
            }
            for row in (acc.get("bonds") or [])
            if isinstance(row, dict)
        ]

        clean_accounts.append(
            {
                "type": acc.get("type"),
                "balance": acc.get("balance"),
                "folios": acc.get("folios") if isinstance(acc.get("folios"), int) else 0,
                "equities": equities,
                "mutual_funds": mutual_funds,
                "bonds": bonds,
            }
        )

    nps_raw = data.get("nps")
    clean_nps = None
    if isinstance(nps_raw, dict):
        schemes = [
            {
                "scheme": row.get("scheme"),
                "tier": row.get("tier"),
                "asset_class": row.get("asset_class"),
                "units": row.get("units"),
                "nav": row.get("nav"),
                "value": row.get("value"),
            }
            for row in (nps_raw.get("schemes") or [])
            if isinstance(row, dict)
        ]
        clean_nps = {
            "value": nps_raw.get("value"),
            "schemes": schemes,
        }

    warnings = data.get("parse_warnings") or []
    return {
        "file_type": str(data.get("file_type") or "").upper() or None,
        "statement_period": {
            "from": period_from,
            "to": period_to,
        },
        "accounts": clean_accounts,
        "nps": clean_nps,
        "parse_warning_count": len(warnings) if isinstance(warnings, list) else 0,
    }


def _fail(code: str, detail: str) -> int:
    sys.stderr.write(json.dumps({"code": code, "detail": detail}))
    sys.stderr.flush()
    return 1


def main() -> int:
    try:
        raw_input = sys.stdin.read()
        payload = json.loads(raw_input)
        pdf_path = payload.get("path") if isinstance(payload, dict) else None
    except Exception:
        return _fail("invalid_request", "Invalid bridge request payload.")

    if not isinstance(pdf_path, str) or not pdf_path.strip() or not os.path.isfile(pdf_path):
        return _fail("file_not_found", "Temporary CAS PDF could not be located.")

    try:
        import casparser
    except Exception:
        return _fail("casparser_missing", "Python casparser package is not installed.")

    try:
        parsed = casparser.read_cas_pdf(pdf_path, "", output="dict")
        data = _to_plain_dict(parsed)
        sanitized = _strip_pii(data)
    except Exception as exc:
        # Emit only the exception class name (never PDF contents, paths, or PII).
        return _fail("cas_parse_failed", f"casparser failed ({type(exc).__name__}).")

    sys.stdout.write(json.dumps(sanitized, ensure_ascii=False))
    sys.stdout.flush()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
