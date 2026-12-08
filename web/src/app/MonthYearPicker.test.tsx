import { useState } from "react";
import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { MonthYearPicker } from "./MonthYearPicker";

function Harness({ initial = "2026-12" }: { initial?: string }) {
  const [value, setValue] = useState(initial);
  return (
    <div>
      <MonthYearPicker value={value} onChange={setValue} />
      <output data-testid="selected-value">{value}</output>
    </div>
  );
}

describe("MonthYearPicker", () => {
  it("steps months with previous and next buttons", () => {
    render(<Harness initial="2026-12" />);

    expect(screen.getByRole("button", { name: "Selected month" })).toHaveTextContent("December 2026");

    fireEvent.click(screen.getByRole("button", { name: "Next month" }));
    expect(screen.getByTestId("selected-value")).toHaveTextContent("2027-01");
    expect(screen.getByRole("button", { name: "Selected month" })).toHaveTextContent("January 2027");

    fireEvent.click(screen.getByRole("button", { name: "Previous month" }));
    expect(screen.getByTestId("selected-value")).toHaveTextContent("2026-12");
  });

  it("opens bounded 12-month grid and selects any year and month", () => {
    render(<Harness initial="2026-12" />);

    fireEvent.click(screen.getByRole("button", { name: "Selected month" }));
    const dialog = screen.getByRole("dialog", { name: "Choose month and year" });
    expect(dialog).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Previous year" }));
    expect(dialog).toHaveTextContent("2025");

    fireEvent.click(screen.getByRole("button", { name: "Mar 2025" }));
    expect(screen.getByTestId("selected-value")).toHaveTextContent("2025-03");
    expect(screen.queryByRole("dialog", { name: "Choose month and year" })).not.toBeInTheDocument();
  });

  it("closes the popover on Escape", () => {
    render(<Harness initial="2026-12" />);

    fireEvent.click(screen.getByRole("button", { name: "Selected month" }));
    expect(screen.getByRole("dialog", { name: "Choose month and year" })).toBeInTheDocument();

    fireEvent.keyDown(window, { key: "Escape" });
    expect(screen.queryByRole("dialog", { name: "Choose month and year" })).not.toBeInTheDocument();
  });
});
