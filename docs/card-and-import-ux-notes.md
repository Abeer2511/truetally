# Plan: voice memos + card/import UX concerns

Status: **PLAN, NOT A GUIDE.** Decisions below are still open. Once the owner answers them, Copilot turns this into one or more Antigravity guides in the `docs/modifications.md` format. Antigravity must **not** build from this file.

Written 2026-12-12. Next free decision ID: **D-116**. All amounts are made up.

---

## Part A — Voice memos ("I paid ₹20 to the auto in cash")

> **PARKED (owner, 2026-12-12):** "drop this idea for now. let's first create the app with a good ui and fix the many bugs." Kept here for reference only. Do not build it.

### A1. What the owner wants

He sends a Telegram voice note from his phone, for example:

- "paid 20rs to auto in cash"
- "Rs200 paid in cash to buy snacks"
- "550 paid in saloon via UPI"

A new **Memos** page in TrueTally lists each note with its date, time, place and text. He uses it in two ways:

1. **Cash he spends.** These notes are his record of cash spending.
2. **Reminders.** At month-end, when he classifies spending, the notes help him remember what each UPI or card line was for.

### A2. What this runs into (plain English)

| Rule | What it says today | Why a Telegram bot conflicts |
|---|---|---|
| D-002 | Data stays on this PC, except text sent to OpenAI | Telegram's servers would see amounts, shops and places. Bot chats are **not** end-to-end encrypted. |
| D-004 | Nothing live: no SMS, no bank APIs | A bot is a live input channel. |
| D-006 / Stage 9 | Phone access is deferred | This is phone access. |
| D-043 | Only `TrueTally.Llm` may use the network | A Telegram client needs its own approved exception, plus a firewall rule for `api.telegram.org`. |
| D-032 | Server listens only on 127.0.0.1 | Telegram cannot push messages to the PC. The app must **ask** Telegram every few seconds ("long polling"), which works because it only makes outgoing calls. |
| D-038 | Only text goes to OpenAI | Sending audio for transcription needs an amendment. |
| D-070 | Limits where the LLM can be used | Reading "550 paid in saloon via UPI" must be done by plain code, not the LLM. |
| D-034 | Secrets are protected with DPAPI | The bot token is a secret, so it must use DPAPI. |
| D-058 | ATM cash counts as spent at withdrawal, under "Cash, not itemised" | A cash memo must **not** create a new expense, or the money is counted twice (see A5). |

**The 24-hour catch.** Telegram keeps undelivered messages for only 24 hours. If the PC is off for a weekend trip, Friday's notes are lost.
**Fix:** the bot replies ✓ only after it has saved the note. If there's no ✓, he forwards the note to the bot again later, and the app uses the original send time.

### A3. Options for capturing notes

| Option | How it works | Good | Bad |
|---|---|---|---|
| **T. Telegram bot** (what he asked for) | Voice note → bot → PC picks it up | Fast, uses an app he already has, and it can send location | Third party, 24-hour loss risk, needs D-002/D-043 exceptions |
| **K. Phone keyboard dictation + Telegram** | Same bot, but he speaks into the keyboard's 🎤 and sends **text** | No audio handling or transcription cost | Still uses Telegram |
| **N. Notes app → paste later** | Dictate into Google Keep, then paste a batch into TrueTally at month-end | No exceptions at all | No automatic time or place, and more manual work |
| **L. Phone opens TrueTally over Wi-Fi** | Small entry page on the home network | No third party | Breaks D-032 (loopback only) and is a Stage 9 item |

**Recommendation:** T, and make the bot also accept **typed or dictated text** so K comes free. He can choose either way at the moment.

### A4. Turning speech into text (only if voice notes are kept)

| Option | Good | Bad |
|---|---|---|
| **OpenAI transcription via the gateway** | Simplest, accurate with Indian English, about ₹0.05 for a short note | Amends D-038: audio is sent to OpenAI |
| **whisper.cpp on this PC** | Audio never leaves the PC | Needs ffmpeg (Telegram audio is OGG/Opus) and whisper binaries, a background process and setup |
| **Text only (option K)** | Nothing to build | He must use keyboard dictation instead of a voice note |

**Recommendation:** OpenAI transcription through the existing gateway, so it counts toward the same usage meter and cap. Delete the audio once transcription succeeds, and keep only the text.

### A5. How memos fit the ledger without double-counting

The rule that matters: **ATM cash is already counted as spent on the day he withdraws it** (D-058).

Example:
- 3 Nov: ATM withdrawal ₹2,000 goes to "Cash, not itemised".
- 5 Nov memo: "paid 20rs to auto in cash".
- 6 Nov memo: "Rs200 paid in cash to buy snacks".

If each memo created a new expense, November would show ₹2,220 of spending from ₹2,000 of cash. **Wrong.**

Instead, at month-end the Memos page says: *"2 cash memos (₹220) — itemise your ATM withdrawal?"* He opens the ₹2,000 withdrawal and uses the **existing** split:

- Local transport ₹20
- Eating out ₹200
- Cash, not itemised ₹1,780

Both memos are then marked **Itemised**.

**UPI or card memos.** "550 paid in saloon via UPI" will appear later on a bank statement as a ₹550 debit. When that line shows up on the Lines page within 0–3 days of the memo, it shows: *"Your note: paid in saloon (6 Nov, Koramangala)"*, with the suggested category *Personal care*. He accepts it in one click, and the memo becomes **Matched**.

The app never posts anything by itself. Memos only make suggestions.

### A6. The Memos page

Columns: **Date & time (IST)** · **Place** · **What he said** · **Amount** · **Method** · **Status** · actions

- Statuses: **Open** → **Matched** (UPI/card) / **Itemised** (cash) / **Dismissed**.
- Filters: month, status and method.
- Amount and method are read from the text by plain code:
  - amount: `20rs`, `Rs200`, `₹550`, `550 rupees` or a bare number;
  - method: cash / UPI / card / GPay / PhonePe, otherwise *unknown*.

  He can edit both fields. The original text is never changed.
- The Close checklist shows *"3 open memos for November"* as a reminder that does not block closing.
- Logs contain the memo ID and counts only. They never contain the text, amount or place (D-063).

### A7. Location

A voice note does **not** carry location. Two ways to add it:

1. After each note, the bot replies with a **📍 Share location** button. One tap sends the GPS point.
2. He uses Telegram's **attach → Location → choose a place**, which sends a place name such as "Green Trends Salon, Koramangala".

The app stores what Telegram sends. To avoid another third party, it does **not** look up an address from raw GPS. A raw point appears as "12.93, 77.62" with a small map link that opens only when he clicks it.

### A8. Proposed tasks (after decisions)

| ID | Task |
|---|---|
| S5B-M1 | Docs: D-116 (Telegram exception), D-117 (memos model), and amendments to D-002, D-038 and D-043; runbook firewall rule; schema; OpenAPI |
| S5B-M2 | `memo` table (additive migration) and Core text reader for amount and method, with tests |
| S5B-M3 | `TrueTally.Telegram`: long-poll service, owner-ID allowlist, DPAPI token, ✓ reply, forwarded-original time, location reply; egress test allowlist update |
| S5B-M4 | Transcription through the gateway (if chosen), audio deleted after success |
| S5B-M5 | Memos page: list, edit, dismiss and filters |
| S5B-M6 | Matching hints on Lines, "itemise ATM cash" helper and the Close checklist reminder |

**Timing.** Stage 5 is a checkpoint with no new features (D-091). Recommend this becomes **Stage 5B**, so it starts after the Stage 5 checkpoint and after the S4 fixture tasks.

---

## Part B — The 9 concerns in `card-and-import-ux-notes.md`

| # | Concern | Recommendation | Size | Decision needed? |
|---|---|---|---|---|
| 8 | SBI Card "Total Amount Due" is rounded to the nearest rupee, so the check fails | For SBI Card only, check against **Total Outstanding**, or allow a difference of **₹1 or less** on that one field. Also show the review JSON pretty-printed and folded. | S | Yes: which of the two |
| 9 | A rejected extraction can't be retried | Add a **Retry parse** button on rejected documents, and let a re-upload of a rejected file re-queue it like an `undone` file does today | S | No |
| 4a | Archive is hard to find, and the warning badge is in the wrong place | Show Archive in the account row's menu and fix where the badge sits | S | No |
| 5 | Can't see whether the OpenAI key works or what it has cost | Show key status (set/not set/last call OK) and this month's usage from `/api/llm/usage`. Add an `openai_key` Health check. **Local tracking only**, with no OpenAI Admin key (D-040). | S | No |
| 3 | Settings are hidden in config files | New **Settings** page for model, soft warning, tokens per document, Python path, 50/30/20 split, idle minutes and backup path. Validate each value and log changes by name only. | M | No |
| 2 | Import guesses the document type and account | Optional **"This is a…"** type picker and **account/card** picker, defaulting to *Auto-detect*. Warn if what he picks disagrees with what the file says. This also fixes SBI Pulse showing only 2 card digits. | M | Yes: optional vs required |
| 1 | Setting up a credit card is confusing | **Card-first form** over the existing credit card account: "You owe ₹12,340 as of" + "First statement starts on". The app works out the minus sign and sets the opening date to the day before. D-052 and D-056 stay. | M | No |
| 4b + 6 | Group FDs/RDs, and record interest rate, instalment and maturity amount | Show a **"Deposits"** group on Accounts. It is only a grouping, not the old FD/RD form that D-115 removed. Add optional fields to the deposit account: rate, monthly instalment or principal, maturity amount. Hide deposit accounts from everyday transaction pickers except transfers. Rollover is a **new** account, with a "Roll over" button that pre-fills it. | M | Yes: store on account vs reuse the unused `fixed_deposits` table |
| 7 | In-app AI helper to split transactions | **Defer to Stage 8** (D-090, D-102). Suggestions must be structured, checked by code and never applied automatically. | L | No (defer) |

**Suggested order**
1. **Batch 1 (quick fixes):** 8, 9, 4a, 5.
2. **Batch 2:** 3, 2, 1.
3. **Batch 3:** 4b + 6.
4. **Later:** 7 in Stage 8, and voice memos in Stage 5B.

Batches 1 and 2 fix things that block his daily use, so they can count as Stage 4 fixes and do not break the Stage 5 "no new features" rule. Batch 3 and voice memos are new features.

---

## Decisions to ask (one at a time)

Voice-memo decisions 1–3 are parked with Part A.

4. ✅ Concern 8: **Total Outstanding** (owner, 2026-12-12).
5. ✅ Concern 2: **Optional** pickers, default Auto-detect, with a mismatch warning (owner, 2026-12-12).
6. ✅ Concern 6: store terms **on the deposit account** (owner, 2026-12-12).
7. ✅ FD in account pickers: **smart**. An FD is shown only when the line date is within ±7 days of its opening date, or on or after its maturity date. RDs are always shown. A "Show all accounts" link is the fallback (owner, 2026-12-12).

The build guide for Antigravity is `docs/modifications-card-import-ux.md`.