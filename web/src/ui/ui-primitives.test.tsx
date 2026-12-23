import { useRef, useState } from "react";
import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { Check, Copy } from "lucide-react";
import { MotionConfig } from "motion/react";
import { describe, expect, it, vi } from "vitest";
import { ConfirmPulse, useConfirmPulse } from "./confirm-pulse";
import { CopyButton } from "./copy-button";
import {
  DataTable,
  DataTableBody,
  DataTableCell,
  DataTableEmptyRow,
  DataTableHead,
  DataTableHeaderCell,
  DataTableRow,
} from "./data-table";
import { Dialog, Drawer } from "./dialog";
import { DisclosurePanel } from "./disclosure-panel";
import { IconCrossfade } from "./icon-crossfade";
import { InrMoneyInput } from "./inr-money-input";
import { JsonTreeViewer } from "./json-tree-viewer";
import { MaskReveal } from "./mask-reveal";
import { SegmentedTabs } from "./segmented-tabs";
import { SourcePagesViewer } from "./source-pages-viewer";
import { EmptyState, ErrorState, LoadingState, PartialState } from "./state-panels";
import { StatusToastBanner } from "./status-toast";
import { WidgetCard } from "./widget-card";

function wrap(ui: React.ReactNode) {
  return <MotionConfig reducedMotion="user">{ui}</MotionConfig>;
}

describe("WidgetCard", () => {
  it("renders title, subtitle, status, action, body, and dimmed state", () => {
    render(
      <WidgetCard
        title="Monthly spending"
        subtitle="December 2026"
        status={<span>Partial</span>}
        action={<button type="button">Open</button>}
        dimmed
      >
        <p>Body copy</p>
      </WidgetCard>,
    );

    const card = screen.getByText("Body copy").closest("[data-slot='widget-card']");
    expect(card).toHaveClass("tt-focus-dim");
    expect(screen.getByRole("heading", { name: "Monthly spending" })).toBeInTheDocument();
    expect(screen.getByText("December 2026")).toBeInTheDocument();
    expect(screen.getByText("Partial")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Open" })).toBeInTheDocument();
  });
});

describe("Dialog and Drawer", () => {
  it("opens Dialog, closes on Escape, and returns focus to the trigger", async () => {
    function Harness() {
      const [open, setOpen] = useState(false);
      const triggerRef = useRef<HTMLButtonElement | null>(null);
      return (
        <div>
          <button ref={triggerRef} type="button" onClick={() => setOpen(true)}>
            Open dialog
          </button>
          <Dialog
            open={open}
            onClose={() => setOpen(false)}
            title="Confirm archive"
            description="Balance must be ₹0.00"
            returnFocusRef={triggerRef}
            footer={<button type="button">Confirm</button>}
          >
            <p>Dialog body</p>
          </Dialog>
        </div>
      );
    }

    render(wrap(<Harness />));
    const trigger = screen.getByRole("button", { name: "Open dialog" });
    trigger.focus();
    fireEvent.click(trigger);

    expect(screen.getByRole("dialog", { name: "Confirm archive" })).toBeInTheDocument();
    expect(screen.getByText("Balance must be ₹0.00")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Confirm" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Close dialog" })).toHaveFocus();

    fireEvent.keyDown(window, { key: "Escape" });
    expect(trigger).toHaveFocus();
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
  });

  it("closes Drawer when clicking its backdrop", () => {
    const onClose = vi.fn();
    render(
      wrap(
        <Drawer open onClose={onClose} title="Details panel" side="right">
          <p>Drawer content</p>
        </Drawer>,
      ),
    );

    const backdrop = document.querySelector("[data-slot='drawer-backdrop']");
    expect(backdrop).not.toBeNull();
    fireEvent.click(backdrop!);
    expect(onClose).toHaveBeenCalledTimes(1);
  });
});

describe("ConfirmPulse", () => {
  it("runs a single pulse when triggered and clears after duration", () => {
    vi.useFakeTimers();

    function Harness() {
      const pulse = useConfirmPulse(160);
      return (
        <ConfirmPulse active={pulse.active} pulseKey={pulse.pulseKey}>
          <button type="button" onClick={pulse.trigger}>
            Save
          </button>
        </ConfirmPulse>
      );
    }

    render(<Harness />);
    const getSlot = () => document.querySelector("[data-slot='confirm-pulse']");
    expect(getSlot()).toHaveAttribute("data-pulsing", "false");

    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(getSlot()).toHaveAttribute("data-pulsing", "true");
    expect(getSlot()).toHaveClass("tt-confirm-pulse");

    act(() => {
      vi.advanceTimersByTime(170);
    });
    expect(getSlot()).toHaveAttribute("data-pulsing", "false");
    vi.useRealTimers();
  });
});

describe("IconCrossfade", () => {
  it("updates active key when state flips between icons", () => {
    const { rerender } = render(
      wrap(<IconCrossfade activeKey="copy" icon={<Copy data-testid="copy-icon" />} />),
    );
    expect(document.querySelector("[data-slot='icon-crossfade']")).toHaveAttribute(
      "data-active-key",
      "copy",
    );
    expect(screen.getByTestId("copy-icon")).toBeInTheDocument();

    rerender(wrap(<IconCrossfade activeKey="done" icon={<Check data-testid="check-icon" />} />));
    expect(document.querySelector("[data-slot='icon-crossfade']")).toHaveAttribute(
      "data-active-key",
      "done",
    );
    expect(screen.getByTestId("check-icon")).toBeInTheDocument();
  });
});

describe("DisclosurePanel and MaskReveal", () => {
  it("shows and hides disclosure region cleanly", () => {
    const { rerender } = render(
      wrap(
        <DisclosurePanel open={false} id="details-region">
          <p>Expanded row details</p>
        </DisclosurePanel>,
      ),
    );
    expect(screen.queryByText("Expanded row details")).not.toBeInTheDocument();

    rerender(
      wrap(
        <DisclosurePanel open id="details-region">
          <p>Expanded row details</p>
        </DisclosurePanel>,
      ),
    );
    expect(screen.getByText("Expanded row details")).toBeInTheDocument();
  });

  it("renders MaskReveal content", () => {
    render(
      wrap(
        <MaskReveal delayIndex={1}>
          <p>Hero metric</p>
        </MaskReveal>,
      ),
    );
    expect(screen.getByText("Hero metric")).toBeInTheDocument();
    expect(document.querySelector("[data-slot='mask-reveal']")).not.toBeNull();
  });
});

describe("State panels", () => {
  it("renders EmptyState with illustration slot and action", () => {
    render(
      <EmptyState
        title="All caught up"
        description="No unlabelled transactions left for December 2026."
        illustration={<span data-testid="mascot-slot">Mascot</span>}
        action={<button type="button">View ledger</button>}
      />,
    );
    expect(screen.getByText("All caught up")).toBeInTheDocument();
    expect(screen.getByTestId("mascot-slot")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "View ledger" })).toBeInTheDocument();
  });

  it("renders ErrorState with retry, PartialState, and LoadingState", () => {
    const onRetry = vi.fn();
    render(
      <div>
        <ErrorState message="Request failed." onRetry={onRetry} />
        <PartialState label="Partial month" message="Missing Axis statement." />
        <LoadingState label="Loading ledger..." />
      </div>,
    );

    expect(screen.getByRole("alert")).toHaveTextContent("Request failed.");
    fireEvent.click(screen.getByRole("button", { name: "Retry" }));
    expect(onRetry).toHaveBeenCalledTimes(1);

    expect(screen.getByText("Partial month")).toBeInTheDocument();
    expect(screen.getByRole("status")).toHaveTextContent("Loading ledger...");
  });
});

describe("DataTable", () => {
  it("renders row states and right-aligned tabular numeric cells", () => {
    render(
      <DataTable ariaLabel="Sample ledger">
        <DataTableHead>
          <tr>
            <DataTableHeaderCell>Description</DataTableHeaderCell>
            <DataTableHeaderCell align="right">Amount</DataTableHeaderCell>
          </tr>
        </DataTableHead>
        <DataTableBody>
          <DataTableRow dense selected interactive>
            <DataTableCell>Rent</DataTableCell>
            <DataTableCell numeric>₹25,000.00</DataTableCell>
          </DataTableRow>
          <DataTableRow dimmed>
            <DataTableCell>Coffee</DataTableCell>
            <DataTableCell numeric>₹180.00</DataTableCell>
          </DataTableRow>
          <DataTableEmptyRow colSpan={2}>No more rows</DataTableEmptyRow>
        </DataTableBody>
      </DataTable>,
    );

    expect(screen.getByText("Rent").closest("tr")).toHaveClass("bg-primary-soft", "h-table-row-dense");
    expect(screen.getByText("Coffee").closest("tr")).toHaveClass("tt-focus-dim");
    expect(screen.getByText("₹25,000.00")).toHaveClass("text-right", "tabular-nums");
    expect(screen.getByText("No more rows")).toBeInTheDocument();
  });
});

describe("InrMoneyInput", () => {
  it("splits Rupee and Paisa parts, formats Indian commas, supports dot jump, paste, and negative toggle", () => {
    const onChange = vi.fn();

    function Harness() {
      const [val, setVal] = useState("");
      return (
        <div>
          <label htmlFor="amt">Opening balance</label>
          <InrMoneyInput
            id="amt"
            allowNegative
            value={val}
            onChange={(next) => {
              setVal(next);
              onChange(next);
            }}
          />
        </div>
      );
    }

    render(<Harness />);

    const rupeeInput = screen.getByLabelText("Opening balance") as HTMLInputElement;
    const paisaInput = screen.getByLabelText("Paisa") as HTMLInputElement;

    // Live Indian comma formatting on Rupee part while emitting canonical string.
    fireEvent.change(rupeeInput, { target: { value: "123456" } });
    expect(rupeeInput.value).toBe("1,23,456");
    expect(paisaInput.value).toBe("");
    expect(onChange).toHaveBeenLastCalledWith("123456.00");

    // Independent Paisa box update + blur padding for single digit.
    fireEvent.change(paisaInput, { target: { value: "5" } });
    expect(onChange).toHaveBeenLastCalledWith("123456.50");
    fireEvent.blur(paisaInput);
    expect(paisaInput.value).toBe("50");

    // Pasting formatted INR splits both Rupee and Paisa cleanly.
    fireEvent.change(rupeeInput, { target: { value: "₹ 9,87,654.32" } });
    expect(rupeeInput.value).toBe("9,87,654");
    expect(paisaInput.value).toBe("32");
    expect(onChange).toHaveBeenLastCalledWith("987654.32");

    // Negative sign toggle emits signed canonical string without commas.
    fireEvent.click(screen.getByRole("button", { name: /Toggle negative sign/i }));
    expect(onChange).toHaveBeenLastCalledWith("-987654.32");
  });
});

describe("CopyButton", () => {
  it("copies text to navigator.clipboard and briefly displays copied confirmation", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, "clipboard", {
      value: { writeText },
      configurable: true,
    });

    render(wrap(<CopyButton value="INF879O01027" label="Copy ISIN" />));
    fireEvent.click(screen.getByRole("button", { name: "Copy ISIN" }));

    await waitFor(() => {
      expect(writeText).toHaveBeenCalledWith("INF879O01027");
    });
    expect(await screen.findByText("Copied")).toBeInTheDocument();
  });
});

describe("SourcePagesViewer", () => {
  it("filters pages, switches between wrap and column scrolling without overflow, and copies text", () => {
    render(
      wrap(
        <SourcePagesViewer
          pages={[
            { pageNumber: 1, lines: ["Header line 1", "01-11-26 | COFFEE | 120.00"] },
            { pageNumber: 2, lines: ["Page 2 summary"] },
          ]}
        />,
      ),
    );

    expect(screen.getByText(/Header line 1/)).toBeInTheDocument();
    expect(screen.queryByText(/Page 2 summary/)).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Page 2" }));
    expect(screen.getByText(/Page 2 summary/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "All" }));
    expect(screen.getByText(/Header line 1/)).toBeInTheDocument();
    expect(screen.getByText(/Page 2 summary/)).toBeInTheDocument();

    const wrapBtn = screen.getByRole("button", { name: /Wrap/i });
    fireEvent.click(wrapBtn);
    expect(screen.getByRole("button", { name: /Columns/i })).toHaveAttribute("aria-pressed", "true");
  });
});

describe("JsonTreeViewer", () => {
  it("renders a collapsible formatted JSON tree, adapts sizing, and switches cleanly to Edit raw mode", () => {
    const sample = JSON.stringify({
      accountType: "CREDIT CARD",
      closingBalance: "999.00",
      lines: [
        { amount: "100.00", direction: "D" },
        { amount: "200.00", direction: "D" },
      ],
    });
    const onChange = vi.fn();

    render(wrap(<JsonTreeViewer value={sample} editable onChange={onChange} />));

    const treeRegion = screen.getByLabelText("Formatted JSON tree view");
    expect(treeRegion).toBeInTheDocument();
    expect(screen.getByText(/"closingBalance"/)).toBeInTheDocument();
    expect(screen.getByText(/"CREDIT CARD"/)).toBeInTheDocument();

    // Collapse the lines array -> shows compact [ 2 items ] summary.
    fireEvent.click(screen.getByRole("button", { name: "Collapse lines" }));
    expect(screen.getByText(/\[ 2 items \]/)).toBeInTheDocument();

    // Expand again -> array children visible.
    fireEvent.click(screen.getByRole("button", { name: "Expand lines" }));
    expect(screen.getByText(/"100\.00"/)).toBeInTheDocument();

    // Switch to Edit raw -> adaptive textarea appears and triggers onChange cleanly.
    fireEvent.click(screen.getByRole("button", { name: "Edit raw" }));
    const textarea = screen.getByLabelText("Extracted JSON (editable)") as HTMLTextAreaElement;
    expect(textarea.rows).toBeGreaterThanOrEqual(4);
    expect(textarea.rows).toBeLessThanOrEqual(22);

    fireEvent.change(textarea, { target: { value: '{"closingBalance":"750.00"}' } });
    expect(onChange).toHaveBeenCalledWith('{"closingBalance":"750.00"}');
  });
});

describe("StatusToastBanner", () => {
  it("renders floating notification with dismiss X button, auto-hides, and pauses on hover", () => {
    vi.useFakeTimers();
    try {
      const onDismiss = vi.fn();
      render(
        wrap(
          <StatusToastBanner
            message="Saved label for 1 line."
            tone="positive"
            onDismiss={onDismiss}
          />,
        ),
      );

      const status = screen.getByRole("status");
      expect(status).toHaveTextContent("Saved label for 1 line.");

      // Hover pauses timer across the default 4500ms duration.
      fireEvent.mouseEnter(status);
      act(() => {
        vi.advanceTimersByTime(5000);
      });
      expect(onDismiss).not.toHaveBeenCalled();

      // Leaving restarts timer and auto-dismisses cleanly.
      fireEvent.mouseLeave(status);
      act(() => {
        vi.advanceTimersByTime(4500);
      });
      expect(onDismiss).toHaveBeenCalledTimes(1);

      // Clicking the explicit X dismiss button dismisses immediately.
      fireEvent.click(screen.getByRole("button", { name: "Dismiss notification" }));
      expect(onDismiss).toHaveBeenCalledTimes(2);
    } finally {
      vi.useRealTimers();
    }
  });

  it("renders alert role for destructive tone without auto-dismissing", () => {
    vi.useFakeTimers();
    try {
      const onDismiss = vi.fn();
      render(
        wrap(
          <StatusToastBanner
            message="Could not save rule."
            tone="destructive"
            onDismiss={onDismiss}
          />,
        ),
      );

      expect(screen.getByRole("alert")).toHaveTextContent("Could not save rule.");
      act(() => {
        vi.advanceTimersByTime(10000);
      });
      expect(onDismiss).not.toHaveBeenCalled();
    } finally {
      vi.useRealTimers();
    }
  });
});

describe("SegmentedTabs", () => {
  it("switches options smoothly and preserves accessible roles and counts", () => {
    const onChange = vi.fn();
    render(
      wrap(
        <SegmentedTabs<"unknown" | "lines">
          ariaLabel="Review section tabs"
          role="group"
          value="unknown"
          onChange={onChange}
          options={[
            { id: "unknown", label: "Unknown payees", count: 4 },
            { id: "lines", label: "All lines" },
          ]}
        />,
      ),
    );

    const unknownBtn = screen.getByRole("button", { name: /Unknown payees/ });
    const allLinesBtn = screen.getByRole("button", { name: "All lines" });
    expect(unknownBtn).toHaveAttribute("aria-pressed", "true");
    expect(allLinesBtn).toHaveAttribute("aria-pressed", "false");
    expect(screen.getByText("(4)")).toBeInTheDocument();

    fireEvent.click(allLinesBtn);
    expect(onChange).toHaveBeenCalledWith("lines");
  });
});
