import { describe, expect, it } from "vitest";
import {
  allocateByWeightsPaise,
  allocateEqualPaise,
  formatHundredthsAsPercent,
  parseScaledHundredths,
} from "./splitCalc";

describe("splitCalc", () => {
  it("divides equal splits with exact paise remainder distribution", () => {
    expect(allocateEqualPaise(50_000n, 5)).toEqual([10_000n, 10_000n, 10_000n, 10_000n, 10_000n]);
    expect(allocateEqualPaise(10_000n, 3)).toEqual([3_334n, 3_333n, 3_333n]);
    expect(allocateEqualPaise(10_000n, 3).map(formatHundredthsAsPercent)).toEqual(["33.34", "33.33", "33.33"]);
  });

  it("allocates unequal ratios and percentages accurately without float drift", () => {
    const weights = [parseScaledHundredths("2")!, parseScaledHundredths("1")!, parseScaledHundredths("1")!];
    expect(allocateByWeightsPaise(50_000n, weights)).toEqual([25_000n, 12_500n, 12_500n]);

    const pctWeights = [
      parseScaledHundredths("40")!,
      parseScaledHundredths("20")!,
      parseScaledHundredths("20")!,
      parseScaledHundredths("20")!,
    ];
    expect(allocateByWeightsPaise(50_000n, pctWeights)).toEqual([20_000n, 10_000n, 10_000n, 10_000n]);

    // Odd total ₹100 split 1:1:2
    const uneven = allocateByWeightsPaise(10_001n, [100n, 100n, 200n]);
    expect(uneven.reduce((a, b) => a + b, 0n)).toBe(10_001n);
  });
});
