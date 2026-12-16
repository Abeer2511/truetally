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
    expect(screen.getByText("5 guides")).toBeInTheDocument();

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
