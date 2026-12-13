import type { LlmUsage } from "@/api/client";
import { formatTimestamp } from "@/lib/dates";
import type { StatusTone } from "@/ui/status-badge";

export interface OpenAiKeyStatusSummary {
  badgeLabel: string;
  tone: StatusTone;
  summaryText: string;
}

export function describeOpenAiKeyStatus(usage: LlmUsage): OpenAiKeyStatusSummary {
  if (!usage.openAiKeyConfigured) {
    return {
      badgeLabel: "Not set",
      tone: "warn",
      summaryText: "OpenAI API key is not set yet. Configure the DPAPI secret on the host.",
    };
  }

  if (usage.lastCallOutcome === "ok") {
    const when = usage.lastCallAt ? ` (${formatTimestamp(usage.lastCallAt)})` : "";
    return {
      badgeLabel: "Last call OK",
      tone: "ok",
      summaryText: `OpenAI key is set · Last call succeeded${when}.`,
    };
  }

  if (usage.lastCallOutcome) {
    const when = usage.lastCallAt ? ` (${formatTimestamp(usage.lastCallAt)})` : "";
    return {
      badgeLabel: "Last call failed",
      tone: "warn",
      summaryText: `OpenAI key is set · Last call failed (${usage.lastCallOutcome})${when}.`,
    };
  }

  return {
    badgeLabel: "Set (untested)",
    tone: "ok",
    summaryText: "OpenAI key is set · No AI calls have run yet.",
  };
}
