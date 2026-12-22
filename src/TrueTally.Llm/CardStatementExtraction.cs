using System.Text.Json;
using TrueTally.Core;
using TrueTally.Importers;

namespace TrueTally.Llm;

/// <summary>
/// Builds structured OpenAI extraction prompts and JSON schemas for Stage 4 credit card statements (D-073, D-074).
/// </summary>
public static class CardStatementExtraction
{
    public const string PromptVersion = "card-v7";
    public const string SchemaVersion = "2.1";

    private sealed record IssuerExtractionSpec(
        string DisplayName,
        string SchemaName,
        string SchemaDescription,
        string SpecificGuidance);

    private static readonly IReadOnlyDictionary<string, IssuerExtractionSpec> Specs =
        new Dictionary<string, IssuerExtractionSpec>(StringComparer.Ordinal)
        {
            [DocTypes.AxisCard] = new(
                DisplayName: "Axis Bank Credit Card Statement (My Zone / Flipkart / VISA / Mastercard)",
                SchemaName: "axis_card_statement_v1",
                SchemaDescription: "Structured credit card statement extracted from an Axis Bank credit card PDF.",
                SpecificGuidance:
                """
                Issuer rules (Axis Bank Credit Card):
                - Header summary line: `Previous Balance - Payments - Credits + Purchase + Cash Advance + Other Debit&Charges = Total Payment Due`.
                - The value row directly below that header has 7 distinct columns left-to-right (separated by `|` column markers; ignore any small-font footnote text to the right of `Total Payment Due`):
                  1. `Previous Balance` (with `Dr`/`Cr`) -> `openingBalance` (positive if `Dr`, negative if `Cr`, `0.00` if zero).
                  2. `Payments` (subtracted `-`) -> `summaryCreditParts[0]`
                  3. `Credits` (subtracted `-`) -> `summaryCreditParts[1]`
                  4. `Purchase` (added `+`) -> `summaryDebitParts[0]`
                  5. `Cash Advance` (added `+`) -> `summaryDebitParts[1]`
                  6. `Other Debit&Charges` (added `+`) -> `summaryDebitParts[2]`
                  7. `Total Payment Due` (result `=`, with `Dr`/`Cr`) -> `closingBalance` (positive if `Dr`, negative if `Cr`, `0.00` if zero). Do NOT use `Minimum Payment Due` or `Credit Limit`.
                - `summaryCreditParts`: copy columns 2 and 3 in order as plain decimals without commas: `[ "<Payments>", "<Credits>" ]`.
                - `summaryDebitParts`: copy columns 4, 5, and 6 in order as plain decimals without commas: `[ "<Purchase>", "<Cash Advance>", "<Other Debit&Charges>" ]`.
                - CRITICAL column-alignment check: NEVER copy column 3 (`Credits`) into `summaryDebitParts`, and NEVER shift columns left when `Cash Advance` and `Other Debit&Charges` are both `"0.00"`. Always read all 5 middle columns `[Payments, Credits, Purchase, Cash Advance, Other Debit&Charges]` between `Previous Balance` and `Total Payment Due` — the first 2 go ONLY to `summaryCreditParts` (matching `direction = "C"` rows), and the last 3 go ONLY to `summaryDebitParts` (matching `direction = "D"` rows).
                - `periodStart` and `periodEnd`: parse `Statement Period` (`DD/MM/YYYY - DD/MM/YYYY`) into `YYYY-MM-DD`.
                - `maskedAccountNumber`: extract the masked card number from `Credit Card Number` or `Card No:` (for example `623564******7161` or `824338******4511`).
                - Table columns under `Account Summary`: `DATE`, `TRANSACTION DETAILS`, `MERCHANT CATEGORY`, `AMOUNT (Rs.)` (plus `CASHBACK EARNED` on Flipkart cards).
                - CRITICAL for Flipkart cards: extract ONLY the `AMOUNT (Rs.)` column for each transaction row. COMPLETELY IGNORE values in the `CASHBACK EARNED` column (wait: do extract a real transaction row whose description is `CASHBACK CREDIT ...` under `AMOUNT (Rs.)`, just never use the right-hand `CASHBACK EARNED` bonus column).
                - Polarity: in `AMOUNT (Rs.)`, `Dr` -> `direction = "D"`, `Cr` -> `direction = "C"`. Preserve positive `amount` strings without commas or `Dr`/`Cr`.
                - `taxHints`: always `[]`.
                - Ignore page 2 `Schedule of charges`, `Important information`, fee schedule tables, interest illustrations, and `MAD Contribution` notes.
                """),
            [DocTypes.SbiCard] = new(
                DisplayName: "SBI Card Statement (SBI Pulse / SimplySave / Cashback)",
                SchemaName: "sbi_card_statement_v1",
                SchemaDescription: "Structured credit card statement extracted from an SBI Card PDF.",
                SpecificGuidance:
                """
                Issuer rules (SBI Card):
                - Top `ACCOUNT SUMMARY` row columns: `Previous Balance`, `Payments, Reversals & other Credits` (or `Payments, Credits & Adjustments` / `Payments & Credits`), `Purchases & Other Debits`, `Fee, Taxes & Interest Charges` (or `Fee, Tax & Interest Charges`), and `Total Outstanding` (alongside `*Total Amount Due` at top-left).
                - `openingBalance`: copy `Previous Balance` digits and decimals without commas (`Dr` positive, `Cr` negative, `0.00` if zero).
                - `closingBalance`: ALWAYS copy `Total Outstanding` digits and decimals without commas from the `ACCOUNT SUMMARY` table (`Dr` positive, `Cr` negative, `0.00` if zero). NEVER use `*Total Amount Due` (SBI Card rounds `*Total Amount Due` to the nearest rupee), `Minimum Amount Due`, `Reward Points`, or `Credit Limit`.
                - `summaryDebitParts`: copy `[ "<Purchases & Other Debits>", "<Fee, Taxes & Interest Charges>" ]` without commas (do NOT add them in your head).
                - `summaryCreditParts`: copy `[ "<Payments, Reversals & other Credits>" ]` without commas.
                - `periodStart` and `periodEnd`: parse `for Statement Period: DD MMM YY to DD MMM YY` into `YYYY-MM-DD`.
                - `maskedAccountNumber`: extract the masked `Credit Card Number` shown near top-left (even if only the last 2 digits are unmasked, e.g. `XXXX XXXX XXXX XX32`).
                - Transaction rows have `Date` formatted like `25 Jul 26` -> convert to `YYYY-MM-DD`, `Transaction Details`, and `Amount` ending with a polarity letter.
                - Extract ONLY rows whose amount ends with `C` (`direction = "C"`, e.g. payments, refunds, cashback, reversals) or `D` (`direction = "D"`, e.g. purchases including `#... (Pay in EMIs)`, fees, `INTEREST ON EMI`, `IGST DB`). If a tax/charge row such as `IGST DB @ 18.00%` or `IGST CR @ 18.00%` has a blank Date cell, inherit the `postingDate` of the row immediately above it.
                - CRITICAL — SKIP greyed-out EMI installment and conversion rows:
                  * NEVER extract rows whose amount ends with `M` (`Monthly Installments`, e.g. `FP EMI 02/06(EXCL TAX 166.39) 13,610.62 M`): those are informational installment lines whose principal is already included in `Previous Balance` and whose interest is already listed separately as an `INTEREST ON EMI ... D` row; they are NOT part of `Purchases & Other Debits` or `summaryDebitParts`.
                  * NEVER extract greyed-out EMI conversion rows with no `C` or `D` suffix after the amount (e.g. `TRANSFER TO MERCHANT EMI 99,536.64`).
                - `taxHints`: copy every `<amount>` from `(EXCL TAX <amount>)` printed on skipped greyed-out `M` / EMI rows in order (for example, `["134.04"]` from `FP EMI 03/06(EXCL TAX 134.04) 13,610.62 M`); return `[]` if none. Do NOT include `(EXCL TAX ...)` amounts from extracted `D`/`C` rows here — only from skipped rows.
                - Note on SBI Card netted GST: when a cycle has both GST credits (e.g. annual fee reversal) and GST debits (e.g. on EMI interest), SBI Card prints only one net `IGST CR` or `IGST DB` line in the table while `ACCOUNT SUMMARY` reports the gross taxes separately; keep extracting only the printed `D`/`C` rows as shown and put skipped `EXCL TAX` values in `taxHints`.
                - Ignore `VALUE ADDED SERVICES` EMI summary tables on page 2, Reward Points summary (`Earned`, `Points`), cash/fuel surcharge waiver summaries (`Savings and Benefits Section` / `Savings and Earnings Summary`), Fee Schedule tables, and multi-page Terms & Conditions / MITC prose pages.
                """),
            [DocTypes.IciciCard] = new(
                DisplayName: "ICICI Bank Credit Card Statement (Amazon Pay / VISA / Mastercard)",
                SchemaName: "icici_card_statement_v1",
                SchemaDescription: "Structured credit card statement extracted from an ICICI Bank credit card PDF.",
                SpecificGuidance:
                """
                Issuer rules (ICICI Bank Credit Card):
                - `STATEMENT SUMMARY` shows 5 headers (`Total Amount due | Previous Balance | Purchases / Charges | Cash Advances | Payments / Credits`), with the formula `Total Amount due = Previous Balance + Purchases / Charges + Cash Advances - Payments / Credits` (note the currency symbol may render as `₹` or `Á` before numbers).
                - CRITICAL visual row-wrapping layout: because the left-side `Total Amount due` box sits slightly higher than the right-side summary row, PdfPig often places `Total Amount due` as a **SINGLE lone number on the line immediately ABOVE the 4-number row** `[Previous Balance | Purchases / Charges | Cash Advances | Payments / Credits]`.
                - Exact mapping (NEVER swap `openingBalance` and `closingBalance`, even when `Purchases / Charges` equals `Total Amount due` or `Payments / Credits` equals `Previous Balance`):
                  * `closingBalance`: the **lone value** under `Total Amount due` (do NOT use `Minimum Amount due` or `Credit Limit`).
                  * `openingBalance`: column **1 of the 4-number row** (`Previous Balance`; `Dr`/positive if owed, `Cr`/negative if overpaid, `0.00` if zero).
                  * `summaryDebitParts`: columns **2 and 3 of the 4-number row** in order without commas: `[ "<Purchases / Charges>", "<Cash Advances>" ]`.
                  * `summaryCreditParts`: column **4 of the 4-number row** without commas: `[ "<Payments / Credits>" ]`.
                - Also cross-check against `Available Credit`: on ICICI statements, `Credit Limit - Available Credit` equals `closingBalance` (`Total Amount due`), not `openingBalance`.
                - `maskedAccountNumber`: extract the masked card number directly above the transactions table (for example `6500XXXXXXXX4727` or `1749XXXXXXXX9272`).
                - Transaction table columns: `Date` (`DD/MM/YYYY`), `SerNo.` (11-digit reference -> put into `reference`), `Transaction Details` (join wrapped trailing country lines like `IN`), `Reward Points` (IGNORE — never treat reward points integers as currency amounts), `Intl. amount`, and `Amount (in ₹)`.
                - Polarity: rows marked `CR` after the amount are credits (`direction = "C"`); unmarked rows are debits (`direction = "D"`).
                - `taxHints`: always `[]`.
                - Ignore pages 2 onward containing cashback promo offers, Minimum Amount Due calculation examples, and Late Payment Charge example tables (`DR. No | Transaction`).
                """),
        };

    public static readonly JsonElement StatementJsonSchema = BuildStatementJsonSchema();

    public static bool IsSupportedCardDocType(string docType) =>
        Specs.ContainsKey(docType);

    public static string FormatParserVersion(string promptVersion, string schemaVersion) =>
        $"{promptVersion}+{schemaVersion}";

    public static LlmStructuredRequest BuildCardRequest(
        string docType,
        int? documentId,
        WordDocument document)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(docType);
        ArgumentNullException.ThrowIfNull(document);

        if (!Specs.TryGetValue(docType, out var spec))
        {
            throw new NotSupportedException($"Card extraction prompt is not configured for docType '{docType}'.");
        }

        var visualPages = PdfVisualTextExtractor.ExtractPages(document, columnSeparator: " | ");
        var documentText = PdfVisualTextExtractor.FormatDocumentPromptText(visualPages);
        var systemPrompt = BuildSystemPrompt(spec);

        return new LlmStructuredRequest(
            Purpose: LlmCallPurposes.ExtractCard,
            DocumentId: documentId,
            SystemPrompt: systemPrompt,
            DocumentText: documentText,
            SchemaName: spec.SchemaName,
            SchemaDescription: spec.SchemaDescription,
            JsonSchema: StatementJsonSchema,
            PromptVersion: PromptVersion,
            SchemaVersion: SchemaVersion,
            PageCount: visualPages.Count);
    }

    private static string BuildSystemPrompt(IssuerExtractionSpec spec) =>
        $$"""
        You extract structured transaction data from an Indian {{spec.DisplayName}} PDF whose visual rows are supplied as plain text with `=== PAGE N ===` markers.
        Return strictly valid JSON matching the schema with zero markdown fences or extra commentary.

        Common rules:
        - `accountType`: always `"CREDIT CARD"`.
        - Do NOT perform mental arithmetic or add numbers together anywhere in the output. Copy every printed summary number directly (exact digits and decimals, WITHOUT rounding and WITHOUT commas) into `openingBalance`, `closingBalance`, `summaryDebitParts`, and `summaryCreditParts` — local C# code computes the sums.
        - All monetary strings (`openingBalance`, `closingBalance`, `summaryDebitParts[]`, `summaryCreditParts[]`, `taxHints[]`, `lines[].amount`): plain decimal strings with 2 decimal places (`"1234.56"`, never `"1,234.56"` — strip all thousands commas, currency symbols, and `Dr`/`Cr` suffixes).
        - Every `lines[].amount` must be strictly positive (`> 0.00`). Put debit/credit sign into `direction` (`"D"` for purchases/charges/fees/interest/GST/cash advance, `"C"` for payments/refunds/reversals/cashback credits).
        - `lines` must list every debit/credit transaction row from the card statement table in document order (skipping only rows explicitly excluded by the issuer rules below), with `postingDate` formatted `YYYY-MM-DD`, 1-based `page` matching `=== PAGE N ===`, and 1-based `rowOnPage` per page.
        - `taxHints`: array of excluded tax decimal strings as specified in issuer rules below, or `[]` if none apply.
        - Copy `description` verbatim as printed (`Transaction Details` column only — do not append the `Amount` column value and never include `|` column separator markers; join wrapped narration lines into a single line under 400 characters). Extract 12-digit UPI/ref or card transaction ref tokens into `reference` when clearly shown, otherwise `null`.
        - Never copy illustrative examples from Terms & Conditions, Minimum Amount Due calculation examples, or Late Payment Fee tables into `lines`.

        {{spec.SpecificGuidance}}
        """;

    private static JsonElement BuildStatementJsonSchema()
    {
        const string schemaJson = """
            {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "accountType",
                "maskedAccountNumber",
                "periodStart",
                "periodEnd",
                "openingBalance",
                "closingBalance",
                "summaryDebitParts",
                "summaryCreditParts",
                "taxHints",
                "lines"
              ],
              "properties": {
                "accountType": { "type": ["string", "null"] },
                "maskedAccountNumber": { "type": ["string", "null"] },
                "periodStart": { "type": ["string", "null"] },
                "periodEnd": { "type": ["string", "null"] },
                "openingBalance": { "type": "string" },
                "closingBalance": { "type": "string" },
                "summaryDebitParts": { "type": "array", "items": { "type": "string" } },
                "summaryCreditParts": { "type": "array", "items": { "type": "string" } },
                "taxHints": { "type": "array", "items": { "type": "string" } },
                "lines": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": [
                      "postingDate",
                      "amount",
                      "direction",
                      "reference",
                      "description",
                      "page",
                      "rowOnPage"
                    ],
                    "properties": {
                      "postingDate": { "type": "string" },
                      "amount": { "type": "string" },
                      "direction": { "type": "string", "enum": ["D", "C"] },
                      "reference": { "type": ["string", "null"] },
                      "description": { "type": "string" },
                      "page": { "type": "integer", "minimum": 1 },
                      "rowOnPage": { "type": "integer", "minimum": 1 }
                    }
                  }
                }
              }
            }
            """;

        using var doc = JsonDocument.Parse(schemaJson);
        return doc.RootElement.Clone();
    }
}
