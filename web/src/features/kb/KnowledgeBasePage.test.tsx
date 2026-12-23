import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it } from "vitest";
import { KnowledgeBasePage } from "./KnowledgeBasePage";

describe("KnowledgeBasePage", () => {
  it("loads all KnowledgeBase markdown guides, filters by topic and search, and renders selected answers", () => {
    render(
      <MemoryRouter>
        <KnowledgeBasePage />
      </MemoryRouter>,
    );

    expect(screen.getByRole("heading", { name: "Knowledge base" })).toBeInTheDocument();
    expect(screen.getByText("29 guides")).toBeInTheDocument();

    // First article is selected by default.
    expect(
      screen.getByRole("heading", {
        name: "How do I split an RD maturity credit (principal + interest)?",
      }),
    ).toBeInTheDocument();

    // Selecting another FAQ updates the article pane.
    fireEvent.click(
      screen.getByRole("button", {
        name: /How do INDmoney LRS, Wallet, and Holdings work together/,
      }),
    );
    expect(
      screen.getByRole("heading", {
        name: "How do INDmoney LRS, Wallet, and Holdings work together, and in what order should I import them?",
      }),
    ).toBeInTheDocument();
    expect(screen.getByText(/Confirm holdings & stage/i)).toBeInTheDocument();

    // Category filter narrows the list.
    fireEvent.click(screen.getByRole("button", { name: "Transfers & Pairing" }));
    expect(
      screen.getByRole("heading", {
        name: "When transferring money from Account 1 to Account 2, how do I label the debit and credit, and what does Pair do?",
      }),
    ).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Income & Taxes" }));
    expect(
      screen.getByRole("heading", {
        name: "How do I label stock dividends and dividend tax?",
      }),
    ).toBeInTheDocument();
    expect(screen.getAllByText(/Income tax \(TDS\)/i).length).toBeGreaterThan(0);

    fireEvent.click(screen.getByRole("button", { name: "Loans & EMIs" }));
    expect(
      screen.getByRole("heading", {
        name: "How do I label EMI credits and interest debits in a loan account?",
      }),
    ).toBeInTheDocument();
    expect(screen.getAllByText(/Loan interest/i).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/Loan from Father/i).length).toBeGreaterThan(0);

    fireEvent.click(screen.getByRole("button", { name: "Investments & Mutual Funds" }));
    expect(
      screen.getByRole("heading", {
        name: "How do I label Mutual Fund SIPs, dividends, and redemptions?",
      }),
    ).toBeInTheDocument();
    expect(screen.getAllByText(/Mutual Funds/i).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/Transfers in transit/i).length).toBeGreaterThan(0);

    fireEvent.click(screen.getByRole("button", { name: "Credit Cards & Opening Balances" }));
    expect(
      screen.getByRole("heading", {
        name: "How do I set opening balances, handle credit card EMIs, and troubleshoot month-end mismatches?",
      }),
    ).toBeInTheDocument();
    expect(screen.getAllByText(/Total Outstanding/i).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/Previous Balance/i).length).toBeGreaterThan(0);

    fireEvent.click(screen.getByRole("button", { name: "Getting Started & Imports" }));
    expect(
      screen.getByRole("heading", {
        name: "How do I unlock a password-protected PDF or Excel file before uploading?",
      }),
    ).toBeInTheDocument();
    expect(screen.getAllByText(/QPDF\.QPDF/i).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/--decrypt/i).length).toBeGreaterThan(0);
    const codeBlocks = Array.from(document.querySelectorAll("pre code"));
    expect(codeBlocks.length).toBeGreaterThanOrEqual(3);
    expect(codeBlocks.some((el) => el.textContent?.includes("C:\\Program Files\\qpdf\\bin\\qpdf.exe"))).toBe(true);

    // Check newly added UI/feature categories load cleanly.
    fireEvent.click(screen.getByRole("button", { name: "Navigation & Workspace" }));
    expect(
      screen.getByRole("heading", {
        name: "What is TrueTally, what does it support today, and what is out of scope?",
      }),
    ).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Dashboard & Spending" }));
    expect(
      screen.getByRole("heading", {
        name: "How do I use the Dashboard and Spending analytics pages?",
      }),
    ).toBeInTheDocument();
    expect(screen.getAllByText(/Allocation grid/i).length).toBeGreaterThan(0);

    fireEvent.click(screen.getByRole("button", { name: "Review & Rules" }));
    expect(
      screen.getByRole("heading", {
        name: "How do I review, filter, label, bulk-edit, split, and pair lines?",
      }),
    ).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Net Worth & Valuations" }));
    expect(
      screen.getByRole("heading", {
        name: "How is Net Worth calculated, and how do Valuation Snapshots and Unrealised Gain work?",
      }),
    ).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Months & Closing" }));
    expect(
      screen.getByRole("heading", {
        name: "How do Months, statement coverage, exemptions, closing, and the session timer work?",
      }),
    ).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Health, Backups & Security" }));
    expect(
      screen.getByRole("heading", {
        name: "How do Health checks, 3-tier backups, diagnostic bundles, and Reset imports work?",
      }),
    ).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Admin & Operations" }));
    expect(
      screen.getByRole("heading", {
        name: "What CLI admin tasks, PowerShell scripts, and disaster recovery steps exist?",
      }),
    ).toBeInTheDocument();

    // Search across all topics after resetting category to All.
    fireEvent.click(screen.getByRole("button", { name: "All" }));
    const searchInput = screen.getByLabelText("Search knowledge base");
    fireEvent.change(searchInput, { target: { value: "outward remittance" } });
    expect(
      screen.getByRole("heading", {
        name: "How should I label Outward Remittance (LRS) debit lines on my bank statement?",
      }),
    ).toBeInTheDocument();

    // Non-matching search shows empty state.
    fireEvent.change(searchInput, { target: { value: "zzzznotfound" } });
    expect(screen.getByText(/No matching knowledge base entries found/i)).toBeInTheDocument();
  });
});
