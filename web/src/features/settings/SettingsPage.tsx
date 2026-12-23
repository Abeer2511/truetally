import { useEffect, useState, type FormEvent } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { fetchSettings, updateSettings, type Settings } from "@/api/client";
import { toDisplayErrorMessage } from "@/lib/errors";
import { normalizeMoneyInput } from "@/lib/money";
import { Button } from "@/ui/button";
import { ConfirmPulse, useConfirmPulse } from "@/ui/confirm-pulse";

interface FormState {
  llmModel: string;
  llmKbVectorStoreId: string;
  llmSoftWarningUsd: string;
  llmMaxInputTokensPerDoc: string;
  casparserPythonPath: string;
  splitNeed: string;
  splitWant: string;
  splitSavings: string;
  sessionIdleMinutes: string;
  externalBackupPath: string;
}

function toFormState(settings: Settings): FormState {
  return {
    llmModel: settings.llmModel ?? "",
    llmKbVectorStoreId: settings.llmKbVectorStoreId ?? "",
    llmSoftWarningUsd: settings.llmSoftWarningUsd ?? "",
    llmMaxInputTokensPerDoc:
      settings.llmMaxInputTokensPerDoc !== undefined
        ? String(settings.llmMaxInputTokensPerDoc)
        : "",
    casparserPythonPath: settings.casparserPythonPath ?? "",
    splitNeed: settings.split503020 ? String(settings.split503020.need) : "50",
    splitWant: settings.split503020 ? String(settings.split503020.want) : "30",
    splitSavings: settings.split503020 ? String(settings.split503020.savings) : "20",
    sessionIdleMinutes:
      settings.sessionIdleMinutes !== undefined ? String(settings.sessionIdleMinutes) : "30",
    externalBackupPath: settings.externalBackupPath ?? "",
  };
}

function parseWholeNumber(raw: string): number | null {
  const trimmed = raw.trim();
  if (!/^\d+$/.test(trimmed)) {
    return null;
  }

  const parsed = Number.parseInt(trimmed, 10);
  return Number.isSafeInteger(parsed) ? parsed : null;
}

export function SettingsPage() {
  const queryClient = useQueryClient();
  const [form, setForm] = useState<FormState | null>(null);
  const [validationError, setValidationError] = useState<string | null>(null);
  const [saveNotice, setSaveNotice] = useState<string | null>(null);
  const savePulse = useConfirmPulse(160);

  const settingsQuery = useQuery({
    queryKey: ["settings"],
    queryFn: fetchSettings,
    retry: false,
  });

  useEffect(() => {
    if (settingsQuery.data) {
      setForm(toFormState(settingsQuery.data));
    }
  }, [settingsQuery.data]);

  const saveMutation = useMutation({
    mutationFn: updateSettings,
    onSuccess: (updated) => {
      setForm(toFormState(updated));
      setValidationError(null);
      setSaveNotice("Settings saved.");
      savePulse.trigger();
      void queryClient.invalidateQueries({ queryKey: ["settings"] });
      void queryClient.invalidateQueries({ queryKey: ["llm-usage"] });
      void queryClient.invalidateQueries({ queryKey: ["health"] });
      void queryClient.invalidateQueries({ queryKey: ["session"] });
    },
    onError: () => {
      setSaveNotice(null);
    },
  });

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!form) {
      return;
    }

    setValidationError(null);
    setSaveNotice(null);

    const trimmedModel = form.llmModel.trim();
    if (!trimmedModel || trimmedModel.length > 60 || /\s/.test(trimmedModel)) {
      setValidationError("OpenAI model must be 1 to 60 characters with no spaces.");
      return;
    }

    const trimmedVectorStoreId = form.llmKbVectorStoreId.trim();
    if (
      trimmedVectorStoreId.length > 0
      && (
        !trimmedVectorStoreId.startsWith("vs_")
        || trimmedVectorStoreId.length > 100
        || /\s/.test(trimmedVectorStoreId)
      )
    ) {
      setValidationError("OpenAI Vector Store ID must start with vs_ and contain no spaces (or be left blank).");
      return;
    }

    let softWarningUsd: string | null = null;
    const rawSoftWarn = form.llmSoftWarningUsd.trim();
    if (rawSoftWarn.length > 0) {
      const normalized = normalizeMoneyInput(rawSoftWarn, { allowNegative: false });
      if (!normalized) {
        setValidationError("Soft monthly AI warning must be a non-negative USD amount (for example 2.00) or blank.");
        return;
      }
      softWarningUsd = normalized;
    }

    const maxTokens = parseWholeNumber(form.llmMaxInputTokensPerDoc);
    if (maxTokens === null || maxTokens < 1000 || maxTokens > 500000) {
      setValidationError("Max input tokens per document must be a whole number between 1000 and 500000.");
      return;
    }

    const trimmedPythonPath = form.casparserPythonPath.trim();
    if (trimmedPythonPath.length > 400) {
      setValidationError("CAS Python path cannot exceed 400 characters.");
      return;
    }

    const need = parseWholeNumber(form.splitNeed);
    const want = parseWholeNumber(form.splitWant);
    const savings = parseWholeNumber(form.splitSavings);
    if (
      need === null || want === null || savings === null
      || need < 0 || want < 0 || savings < 0
      || need > 100 || want > 100 || savings > 100
      || need + want + savings !== 100
    ) {
      setValidationError("Need, Want, and Savings targets must be whole percentages adding up to 100.");
      return;
    }

    const idleMinutes = parseWholeNumber(form.sessionIdleMinutes);
    if (idleMinutes === null || idleMinutes < 5 || idleMinutes > 240) {
      setValidationError("Auto-lock timeout must be between 5 and 240 minutes.");
      return;
    }

    const trimmedBackupPath = form.externalBackupPath.trim();
    if (trimmedBackupPath.length > 400) {
      setValidationError("External backup mirror folder cannot exceed 400 characters.");
      return;
    }

    saveMutation.mutate({
      llmModel: trimmedModel,
      llmKbVectorStoreId: trimmedVectorStoreId.length > 0 ? trimmedVectorStoreId : null,
      llmSoftWarningUsd: softWarningUsd,
      llmMaxInputTokensPerDoc: maxTokens,
      casparserPythonPath: trimmedPythonPath.length > 0 ? trimmedPythonPath : null,
      split503020: { need, want, savings },
      sessionIdleMinutes: idleMinutes,
      externalBackupPath: trimmedBackupPath.length > 0 ? trimmedBackupPath : null,
    });
  }

  return (
    <div className="tt-reveal space-y-6">
      <header>
        <h1 className="text-title font-medium text-foreground">Settings</h1>
        <p className="mt-1 text-sm text-muted-foreground">
          Configure AI statement extraction, CAS Python fallback, budget targets, session auto-lock,
          and secondary backup mirror location.
        </p>
      </header>

      {settingsQuery.isLoading || !form ? (
        <section className="rounded-lg border border-border bg-card p-5">
          <p className="text-sm text-muted-foreground">Loading settings...</p>
        </section>
      ) : settingsQuery.isError ? (
        <section className="rounded-lg border border-destructive bg-card p-5" role="alert">
          <p className="text-sm text-destructive">
            Could not load settings:{" "}
            {toDisplayErrorMessage(settingsQuery.error, "Please try again.")}
          </p>
        </section>
      ) : (
        <form onSubmit={handleSubmit} noValidate className="space-y-6">
          <section
            aria-labelledby="ai-importers-heading"
            className="rounded-lg border border-border bg-card p-5 space-y-4"
          >
            <div>
              <h2 id="ai-importers-heading" className="text-base font-medium text-foreground">
                AI extraction &amp; statement importers
              </h2>
              <p className="mt-0.5 text-xs text-muted-foreground">
                Applies to card statements sent through OpenAI and CDSL CAS PDFs.
              </p>
            </div>

            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
              <div className="flex flex-col gap-1.5">
                <label htmlFor="setting-llm-model" className="text-xs font-medium text-secondary-foreground">
                  OpenAI model
                </label>
                <input
                  id="setting-llm-model"
                  type="text"
                  value={form.llmModel}
                  onChange={(e) => setForm({ ...form, llmModel: e.target.value })}
                  placeholder="gpt-4o-mini"
                  className="h-nav-row rounded-md border border-input bg-background px-3 text-sm text-foreground"
                />
                <span className="text-xs text-muted-foreground">
                  OpenAI model name (1–60 characters, no spaces).
                </span>
              </div>

              <div className="flex flex-col gap-1.5">
                <label htmlFor="setting-llm-soft-warning" className="text-xs font-medium text-secondary-foreground">
                  Soft monthly AI cost warning (USD)
                </label>
                <input
                  id="setting-llm-soft-warning"
                  type="text"
                  inputMode="decimal"
                  value={form.llmSoftWarningUsd}
                  onChange={(e) => setForm({ ...form, llmSoftWarningUsd: e.target.value })}
                  placeholder="2.00"
                  className="h-nav-row rounded-md border border-input bg-background px-3 text-sm tabular-nums text-foreground"
                />
                <span className="text-xs text-muted-foreground">
                  Shows a gentle warning above this monthly spend (leave blank to disable).
                </span>
              </div>

              <div className="flex flex-col gap-1.5">
                <label htmlFor="setting-llm-max-tokens" className="text-xs font-medium text-secondary-foreground">
                  Max input tokens per document
                </label>
                <input
                  id="setting-llm-max-tokens"
                  type="number"
                  min={1000}
                  max={500000}
                  value={form.llmMaxInputTokensPerDoc}
                  onChange={(e) => setForm({ ...form, llmMaxInputTokensPerDoc: e.target.value })}
                  className="h-nav-row rounded-md border border-input bg-background px-3 text-sm tabular-nums text-foreground"
                />
                <span className="text-xs text-muted-foreground">
                  Safety cap between 1,000 and 500,000 tokens per PDF.
                </span>
              </div>

              <div className="flex flex-col gap-1.5">
                <label htmlFor="setting-llm-kb-vector-store-id" className="text-xs font-medium text-secondary-foreground">
                  OpenAI Vector Store ID (Ask KB)
                </label>
                <input
                  id="setting-llm-kb-vector-store-id"
                  type="text"
                  value={form.llmKbVectorStoreId}
                  onChange={(e) => setForm({ ...form, llmKbVectorStoreId: e.target.value })}
                  placeholder="vs_..."
                  className="h-nav-row rounded-md border border-input bg-background px-3 text-sm text-foreground"
                />
                <span className="text-xs text-muted-foreground">
                  Vector Store ID from your OpenAI Platform org for the Ask KB chat drawer (starts with vs_).
                </span>
              </div>

              <div className="flex flex-col gap-1.5">
                <label htmlFor="setting-casparser-python" className="text-xs font-medium text-secondary-foreground">
                  Python path for CAS statements (casparser)
                </label>
                <input
                  id="setting-casparser-python"
                  type="text"
                  value={form.casparserPythonPath}
                  onChange={(e) => setForm({ ...form, casparserPythonPath: e.target.value })}
                  placeholder="Auto-detect from PATH"
                  className="h-nav-row rounded-md border border-input bg-background px-3 text-sm text-foreground"
                />
                <span className="text-xs text-muted-foreground">
                  Optional full path to python.exe (leave blank to use default PATH).
                </span>
              </div>
            </div>
          </section>

          <section
            aria-labelledby="ledger-security-heading"
            className="rounded-lg border border-border bg-card p-5 space-y-4"
          >
            <div>
              <h2 id="ledger-security-heading" className="text-base font-medium text-foreground">
                Budget targets, security &amp; backups
              </h2>
              <p className="mt-0.5 text-xs text-muted-foreground">
                Controls your 50 / 30 / 20 target split, idle lock timer, and backup mirror path.
              </p>
            </div>

            <div className="grid grid-cols-1 gap-4 sm:grid-cols-3">
              <div className="flex flex-col gap-1.5">
                <label htmlFor="setting-split-need" className="text-xs font-medium text-secondary-foreground">
                  Need target (%)
                </label>
                <input
                  id="setting-split-need"
                  type="number"
                  min={0}
                  max={100}
                  value={form.splitNeed}
                  onChange={(e) => setForm({ ...form, splitNeed: e.target.value })}
                  className="h-nav-row rounded-md border border-input bg-background px-3 text-sm tabular-nums text-foreground"
                />
              </div>

              <div className="flex flex-col gap-1.5">
                <label htmlFor="setting-split-want" className="text-xs font-medium text-secondary-foreground">
                  Want target (%)
                </label>
                <input
                  id="setting-split-want"
                  type="number"
                  min={0}
                  max={100}
                  value={form.splitWant}
                  onChange={(e) => setForm({ ...form, splitWant: e.target.value })}
                  className="h-nav-row rounded-md border border-input bg-background px-3 text-sm tabular-nums text-foreground"
                />
              </div>

              <div className="flex flex-col gap-1.5">
                <label htmlFor="setting-split-savings" className="text-xs font-medium text-secondary-foreground">
                  Savings target (%)
                </label>
                <input
                  id="setting-split-savings"
                  type="number"
                  min={0}
                  max={100}
                  value={form.splitSavings}
                  onChange={(e) => setForm({ ...form, splitSavings: e.target.value })}
                  className="h-nav-row rounded-md border border-input bg-background px-3 text-sm tabular-nums text-foreground"
                />
              </div>
            </div>

            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
              <div className="flex flex-col gap-1.5">
                <label htmlFor="setting-idle-minutes" className="text-xs font-medium text-secondary-foreground">
                  Auto-lock timeout (minutes)
                </label>
                <input
                  id="setting-idle-minutes"
                  type="number"
                  min={5}
                  max={240}
                  value={form.sessionIdleMinutes}
                  onChange={(e) => setForm({ ...form, sessionIdleMinutes: e.target.value })}
                  className="h-nav-row rounded-md border border-input bg-background px-3 text-sm tabular-nums text-foreground"
                />
                <span className="text-xs text-muted-foreground">
                  Locks the vault after 5 to 240 minutes without activity.
                </span>
              </div>

              <div className="flex flex-col gap-1.5">
                <label htmlFor="setting-external-backup" className="text-xs font-medium text-secondary-foreground">
                  External backup mirror folder
                </label>
                <input
                  id="setting-external-backup"
                  type="text"
                  value={form.externalBackupPath}
                  onChange={(e) => setForm({ ...form, externalBackupPath: e.target.value })}
                  placeholder="Optional path containing truetally-backup.marker"
                  className="h-nav-row rounded-md border border-input bg-background px-3 text-sm text-foreground"
                />
                <span className="text-xs text-muted-foreground">
                  Secondary folder checked during automated backups (leave blank if unused).
                </span>
              </div>
            </div>
          </section>

          {validationError ? (
            <p className="text-sm text-destructive" role="alert">
              {validationError}
            </p>
          ) : null}

          {saveMutation.isError ? (
            <p className="text-sm text-destructive" role="alert">
              {toDisplayErrorMessage(saveMutation.error, "Could not save settings.")}
            </p>
          ) : null}

          {saveNotice ? (
            <p className="text-sm text-positive" role="status">
              {saveNotice}
            </p>
          ) : null}

          <div className="flex justify-end">
            <ConfirmPulse active={savePulse.active} pulseKey={savePulse.pulseKey}>
              <Button type="submit" disabled={saveMutation.isPending}>
                {saveMutation.isPending ? "Saving..." : "Save settings"}
              </Button>
            </ConfirmPulse>
          </div>
        </form>
      )}
    </div>
  );
}
