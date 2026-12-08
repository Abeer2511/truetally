import { describe, expect, it } from "vitest";
import {
  formatInr,
  formatMoney,
  formatMoneyOrDash,
  isNegativeMoney,
  isValidMoneyString,
  isZeroMoney,
} from "./money";

describe("money formatting", () => {
  it("formats INR decimal strings with Indian grouping", () => {
    expect(formatInr("0.00")).toBe("₹0.00");
    expect(formatInr("-0.00")).toBe("₹0.00");
    expect(formatInr("195.00")).toBe("₹195.00");
    expect(formatInr("-195.00")).toBe("-₹195.00");
    expect(formatInr("1000.00")).toBe("₹1,000.00");
    expect(formatInr("41250.00")).toBe("₹41,250.00");
    expect(formatInr("123456.00")).toBe("₹1,23,456.00");
    expect(formatInr("-12345678.90")).toBe("-₹1,23,45,678.90");
    expect(formatInr("00041250.00")).toBe("₹41,250.00");
  });

  it("can omit zero decimals without truncating non-zero paise", () => {
    expect(formatInr("123456.00", { decimals: false })).toBe("₹1,23,456");
    expect(formatInr("123456.75", { decimals: false })).toBe("₹1,23,456.75");
  });

  it("preserves exact precision for 16-digit decimal(18,2) values", () => {
    expect(formatInr("9999999999999999.99")).toBe("₹9,99,99,99,99,99,99,999.99");
  });

  it("formats non-INR currencies without number conversion", () => {
    expect(formatMoney("123456.78", "USD")).toBe("$123,456.78");
    expect(formatMoney("-42.50", "USD")).toBe("-$42.50");
    expect(formatMoney("12345.67", "EUR")).toBe("EUR 12,345.67");
    expect(formatMoneyOrDash(null)).toBe("—");
    expect(formatMoneyOrDash(undefined)).toBe("—");
    expect(formatMoneyOrDash("41250.00")).toBe("₹41,250.00");
  });

  it("checks sign and validity purely from strings", () => {
    expect(isValidMoneyString("41250.00")).toBe(true);
    expect(isValidMoneyString("-195.00")).toBe(true);
    expect(isValidMoneyString("12.3")).toBe(false);
    expect(isValidMoneyString("1,000.00")).toBe(false);
    expect(isZeroMoney("0.00")).toBe(true);
    expect(isZeroMoney("-0.00")).toBe(true);
    expect(isZeroMoney("0.01")).toBe(false);
    expect(isNegativeMoney("-195.00")).toBe(true);
    expect(isNegativeMoney("-0.00")).toBe(false);
    expect(isNegativeMoney("195.00")).toBe(false);
  });

  it("rejects malformed money strings", () => {
    expect(() => formatInr("")).toThrow();
    expect(() => formatInr("abc")).toThrow();
    expect(() => formatInr("12.3")).toThrow();
    expect(() => formatInr("12.345")).toThrow();
    expect(() => formatInr("1,000.00")).toThrow();
    expect(() => formatInr("1e5")).toThrow();
  });
});
