import { describe, expect, it } from "vitest";
import { ApiError } from "@/api/client";
import {
  describeDocumentError,
  describeHttpStatus,
  toDisplayErrorMessage,
} from "./errors";

describe("errors helpers", () => {
  it("translates network TypeError and HTTP statuses to plain-English messages", () => {
    expect(toDisplayErrorMessage(new TypeError("Failed to fetch"), "Fallback")).toContain(
      "Could not reach TrueTally",
    );
    expect(toDisplayErrorMessage(new Error("Custom error"), "Fallback")).toBe("Custom error");
    expect(
      toDisplayErrorMessage(new ApiError(401, "Unlock", "locked"), "Fallback"),
    ).toContain("TrueTally is locked");
    expect(describeHttpStatus(502)).toContain("Could not reach the TrueTally service");
    expect(describeHttpStatus(500)).toContain("Something went wrong inside TrueTally");
  });

  it("explains document and job rejection codes clearly", () => {
    expect(describeDocumentError("unknown_layout")).toContain("SBI or Axis");
    expect(describeDocumentError("no_text_layer")).toContain("Save as PDF");
    expect(describeDocumentError("running_balance", "balance_check_failed")).toContain(
      "balance or total check",
    );
    expect(describeDocumentError("unknown_custom_code")).toBeNull();
  });
});
