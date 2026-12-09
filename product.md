# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Users

One owner uses TrueTally on his Windows machine to import financial documents, review and reconcile transactions, and understand spending and net worth.

## Product Purpose

TrueTally is a single-owner personal-finance ledger and adviser. Its staged goal is to turn bank-statement imports into a trustworthy ledger and useful financial views, beginning with an SBI statement-to-spending-chart workflow.

## Positioning

The confirmed mechanism is a private, local Windows application backed by a double-entry ledger. The comparative market position is not established; do not make superiority or performance claims.

## Operating Context

The owner uses the browser UI on the same Windows machine as the local service. The UI is locked until the owner unlocks it. Development and tests use synthetic data and LocalDB; real financial data is outside the agent's access.

## Capabilities and Constraints

- The product is single-owner and runs locally on Windows.
- The ledger uses balanced double-entry postings; posted entries and statement lines are immutable.
- Statement documents are parsed in code. Any later language-model use must go through the stage-four gateway.
- Product scope is staged: the first working path is an SBI PDF to a spending chart; net-worth and adviser capabilities come later.
- Money sent over the API is represented as a decimal string.

## Brand Commitments

- The product name is TrueTally.
- The interface is light-theme only.
- An original mascot is planned; it remains static until the adviser exists and is never the only severity signal.
- No additional logo, voice, or brand-color commitment is established in the current product documents.

## Evidence on Hand

- The repository contains product, architecture, schema, API-contract, and decision documents.
- No verified testimonials, customer counts, performance claims, or marketing proof are established; do not invent them.

## Product Principles

- Keep personal financial data local and behind the unlock gate.
- Preserve ledger integrity and make financial views traceable to their source records.
- Parse statements deterministically; constrain any future language-model work to its documented gateway.
- Add capabilities in the agreed stage order rather than implying future features are already available.