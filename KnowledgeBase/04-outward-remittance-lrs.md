# How should I label Outward Remittance (LRS) debit lines on my bank statement?

Category: INDmoney & Remittances
Tags: outward remittance, lrs, us_broker, indmoney, gst, tcs, fees

How you label each debit depends on what the line represents:

### 1. Remittance to your own US broker / investment account (e.g. INDmoney)
1. Open **Everyday -> Review -> All lines** (`/lines`) and click **Label** on the bank LRS debit line.
2. Set **Entry kind** to **Investment** (or **Transfer**).
3. Choose **Target account (optional)**:
   - Leave as **`Transfers in transit (default)`** if you also import your **`lrs.xlsx`** report (TrueTally matches your bank debit to the LRS deposit as an `lrs` transfer using `INR + GST` and clears `Transfers in transit` to `₹0.00`).
   - Pick your **`us_broker`** account directly only if you do not import `lrs.xlsx`.
4. Click **Save label** (and later **Pair** the bank debit with the LRS row under **Review -> Transfers & loans** with **Link kind = LRS**).

### 2. Separate bank charge / FX fee / GST / TCS lines
- **Forex fee / GST / bank charge line:** **Entry kind = Spend**, **Category = Bank and card fees**.
- **TCS (Tax Collected at Source) line:** **Entry kind = Spend**, **Category = Income tax (TDS)**.

### 3. If the bank bundled remittance + fee/TCS into one debit line
TrueTally does not allow mixing a `us_broker` account and an expense/tax category in one debit split:
1. On **Review -> All lines**, label the full bank debit as **Investment -> `us_broker`** (or **Transfers in transit** if matching `lrs.xlsx`).
2. If you want a separate non-LRS fee or TCS broken out from `us_broker`, open **Everyday -> Ledger** (`/ledger`), click **New manual entry**, choose **Kind = Spend**, and post `-fee` on your `us_broker` account and `+fee` on **Bank and card fees** or **Income tax (TDS)** (`Posting sum: ₹0.00`), then click **Post entry**.
*(Note: When importing `lrs.xlsx`, INDmoney's `GST Charged` column is already booked automatically to **Bank and card fees**.)*

### 4. Foreign payment to someone else (not your own account)
- On **Review -> All lines**, label as **Spend** with the matching expense category (**Education**, **Family support**, **Travel**, **Gifts**, **Subscriptions**, etc.).
