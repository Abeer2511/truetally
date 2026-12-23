# How do I configure Settings and set up the Ask KB chatbot?

Category: Health, Backups & Security
Tags: settings, openai model, vector store, ask kb, soft warning, max tokens, casparser, 50 30 20, idle timeout, external backup path

Open **System -> Settings** (`/settings`) to configure AI extraction, the **Ask KB** chatbot, CDSL CAS Python path, 50/30/20 budget targets, auto-lock timeout, and your secondary backup mirror folder.

---

### 1. Settings fields (`System -> Settings`, `/settings`)

#### AI extraction & statement importers
- **OpenAI model:** Model name used for credit card PDF extraction and **Ask KB** chat (1-60 characters, no spaces, e.g. `gpt-4o-mini` or `gpt-6-luna`).
- **Soft monthly AI cost warning (USD):** Optional monthly USD threshold (e.g. `2.00`). When reached, **Health** and **Import** show a gentle amber notice; TrueTally never hard-blocks your private API calls. Leave blank to disable.
- **Max input tokens per document:** Safety cap per PDF (`1,000` to `500,000`, default `40,000`). Documents exceeding this limit are refused before any OpenAI API call (`refused_size`).
- **OpenAI Vector Store ID (Ask KB):** Your OpenAI Platform Vector Store ID (must start with `vs_`, no spaces) containing these uploaded Knowledge Base `.md` files. Leave blank to disable **Ask KB**.
- **Python path for CAS statements (casparser):** Optional full path to `python.exe` (for example a `truetally-svc`-readable venv containing `casparser`). Leave blank to auto-detect Python from `PATH`.

#### Budget targets, security & backups
- **Need target (%), Want target (%), Savings target (%):** Whole percentages adding up to `100` (default `50 / 30 / 20`).
- **Auto-lock timeout (minutes):** Inactivity timeout between `5` and `240` minutes (default `30`).
- **External backup mirror folder:** Optional secondary folder path (e.g. `D:\TrueTally-backup`) containing a `truetally-backup.marker` file where completed encrypted backups are mirrored automatically.

Click **Save settings** at the bottom right when done.

---

### 2. Setting up and using **Ask KB**
**Ask KB** is a knowledge-base-only assistant available from the top bar on **every** page:

#### Setup steps (one-time)
1. Save your OpenAI API key on the service account using `--task set-openai-key` (see Guide 28).
2. In your OpenAI Platform API key permissions, allow **Vector stores** (read/search). Keep Assistants and Batch disabled.
3. Create a Vector Store in your OpenAI Platform org, upload the Markdown files from `KnowledgeBase/`, and copy its `vs_...` ID.
4. Open **System -> Settings** (`/settings`), paste the `vs_...` ID into **OpenAI Vector Store ID (Ask KB)**, and click **Save settings**.

#### Using Ask KB & privacy guarantees
- Click **Ask KB** in the sticky top bar on any screen to open the drawer.
- Type your question and press **Enter** to send (**Shift+Enter** for a new line; click **New chat** to clear history; press **Escape** to close).
- **Zero financial data sent:** **Ask KB** uses `file_search` on your Knowledge Base Vector Store only with `store: false`—no ledger entries, transactions, account names, or balances are ever sent to OpenAI.
- **Scope boundary:** **Ask KB** only answers questions about using TrueTally based on the Knowledge Base. Out-of-scope questions (general coding, unrelated personal finance/stock advice, trivia, etc.) are politely declined.
- **Session memory:** Chat history lives only in browser memory during the current tab (up to 20 messages per request) and resets when you refresh the page or click **New chat**.
