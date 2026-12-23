import { useEffect, useMemo, useRef, useState } from "react";
import { ChevronDown, ChevronRight, Code2, ListTree } from "lucide-react";
import { cn } from "@/lib/utils";
import { Button } from "./button";
import { CopyButton } from "./copy-button";

type JsonPrimitive = string | number | boolean | null;
type JsonValue = JsonPrimitive | JsonValue[] | { [key: string]: JsonValue };

interface ParsedJsonState {
  valid: true;
  data: JsonValue;
  formatted: string;
}

interface InvalidJsonState {
  valid: false;
  error: string;
  formatted: string;
}

function tryParseJsonValue(raw: string): ParsedJsonState | InvalidJsonState {
  const trimmed = raw.trim();
  if (!trimmed) {
    return {
      valid: false,
      error: "JSON payload is empty.",
      formatted: raw,
    };
  }

  try {
    const parsed = JSON.parse(trimmed) as JsonValue;
    return {
      valid: true,
      data: parsed,
      formatted: JSON.stringify(parsed, null, 2),
    };
  } catch (err) {
    const message = err instanceof Error ? err.message : "Invalid JSON syntax.";
    return {
      valid: false,
      error: message,
      formatted: raw,
    };
  }
}

function isContainer(value: JsonValue): value is JsonValue[] | Record<string, JsonValue> {
  return value !== null && typeof value === "object";
}

function collectContainerPaths(value: JsonValue, path = "$"): string[] {
  if (!isContainer(value)) {
    return [];
  }

  const paths: string[] = [path];
  if (Array.isArray(value)) {
    value.forEach((item, index) => {
      paths.push(...collectContainerPaths(item, `${path}[${index}]`));
    });
  } else {
    for (const [k, v] of Object.entries(value)) {
      paths.push(...collectContainerPaths(v, `${path}.${k}`));
    }
  }
  return paths;
}

function collectDefaultCollapsedPaths(value: JsonValue, path = "$", depth = 0): Set<string> {
  const collapsed = new Set<string>();

  function walk(node: JsonValue, nodePath: string, d: number) {
    if (!isContainer(node)) {
      return;
    }

    if (Array.isArray(node)) {
      if (d >= 1 && node.length > 6) {
        collapsed.add(nodePath);
      }
      node.forEach((item, idx) => walk(item, `${nodePath}[${idx}]`, d + 1));
      return;
    }

    const entries = Object.entries(node);
    if (d >= 2 && entries.length > 6) {
      collapsed.add(nodePath);
    }
    for (const [k, v] of entries) {
      walk(v, `${nodePath}.${k}`, d + 1);
    }
  }

  walk(value, path, depth);
  return collapsed;
}

function summarizeCollapsed(value: JsonValue[] | Record<string, JsonValue>): string {
  if (Array.isArray(value)) {
    return `[ ${value.length} ${value.length === 1 ? "item" : "items"} ]`;
  }

  const keys = Object.keys(value);
  return `{ ${keys.length} ${keys.length === 1 ? "key" : "keys"} }`;
}

function renderPrimitive(value: JsonPrimitive) {
  if (value === null) {
    return <span className="text-muted-foreground">null</span>;
  }
  if (typeof value === "boolean") {
    return <span className="text-warning">{value ? "true" : "false"}</span>;
  }
  if (typeof value === "number") {
    return <span className="text-primary tabular-nums">{String(value)}</span>;
  }
  return (
    <span className="text-positive break-all [overflow-wrap:anywhere]">
      {JSON.stringify(value)}
    </span>
  );
}

interface JsonTreeNodeProps {
  keyName: string | null;
  value: JsonValue;
  path: string;
  collapsed: Set<string>;
  onToggle: (path: string) => void;
  isLast: boolean;
}

function JsonTreeNode({
  keyName,
  value,
  path,
  collapsed,
  onToggle,
  isLast,
}: JsonTreeNodeProps) {
  const trailingComma = isLast ? "" : ",";

  if (!isContainer(value)) {
    return (
      <div className="flex min-w-0 items-baseline gap-1 py-0 pl-4 leading-relaxed">
        {keyName !== null ? (
          <span className="shrink-0 font-medium text-foreground">
            {JSON.stringify(keyName)}
            <span className="text-muted-foreground">: </span>
          </span>
        ) : null}
        <span className="min-w-0">
          {renderPrimitive(value)}
          <span className="text-muted-foreground">{trailingComma}</span>
        </span>
      </div>
    );
  }

  const isArray = Array.isArray(value);
  const entries: Array<[string | null, JsonValue, string]> = isArray
    ? value.map((item, idx) => [null, item, `${path}[${idx}]`])
    : Object.entries(value).map(([k, v]) => [k, v, `${path}.${k}`]);

  const openBrace = isArray ? "[" : "{";
  const closeBrace = isArray ? "]" : "}";

  if (entries.length === 0) {
    return (
      <div className="flex min-w-0 items-baseline gap-1 pl-4 leading-relaxed">
        {keyName !== null ? (
          <span className="font-medium text-foreground">
            {JSON.stringify(keyName)}
            <span className="text-muted-foreground">: </span>
          </span>
        ) : null}
        <span className="text-muted-foreground">
          {openBrace}
          {closeBrace}
          {trailingComma}
        </span>
      </div>
    );
  }

  const isCollapsed = collapsed.has(path);

  return (
    <div className="min-w-0">
      <div className="flex min-w-0 items-center gap-1 leading-relaxed">
        <button
          type="button"
          aria-expanded={!isCollapsed}
          aria-label={
            keyName !== null
              ? `${isCollapsed ? "Expand" : "Collapse"} ${keyName}`
              : `${isCollapsed ? "Expand" : "Collapse"} ${isArray ? "array" : "object"}`
          }
          onClick={() => onToggle(path)}
          className="inline-flex size-5 shrink-0 items-center justify-center rounded-sm text-muted-foreground hover:bg-card hover:text-foreground"
        >
          {isCollapsed ? (
            <ChevronRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
          ) : (
            <ChevronDown className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
          )}
        </button>

        {keyName !== null ? (
          <span className="font-medium text-foreground">
            {JSON.stringify(keyName)}
            <span className="text-muted-foreground">: </span>
          </span>
        ) : null}

        {isCollapsed ? (
          <button
            type="button"
            onClick={() => onToggle(path)}
            className="rounded-sm bg-card px-2 py-0 text-xs text-muted-foreground hover:text-foreground"
          >
            {summarizeCollapsed(value)}
            <span>{trailingComma}</span>
          </button>
        ) : (
          <span className="text-muted-foreground">{openBrace}</span>
        )}
      </div>

      {!isCollapsed ? (
        <div className="ml-2 min-w-0 border-l border-border pl-2">
          {entries.map(([childKey, childVal, childPath], idx) => (
            <JsonTreeNode
              key={childPath}
              keyName={childKey}
              value={childVal}
              path={childPath}
              collapsed={collapsed}
              onToggle={onToggle}
              isLast={idx === entries.length - 1}
            />
          ))}
        </div>
      ) : null}

      {!isCollapsed ? (
        <div className="pl-4 text-muted-foreground leading-relaxed">
          {closeBrace}
          {trailingComma}
        </div>
      ) : null}
    </div>
  );
}

export interface JsonTreeViewerProps {
  value: string;
  title?: string;
  editable?: boolean;
  onChange?: (nextValue: string) => void;
  textareaId?: string;
  className?: string;
}

export function JsonTreeViewer({
  value,
  title = "Extracted JSON",
  editable = false,
  onChange,
  textareaId,
  className,
}: JsonTreeViewerProps) {
  const parsedState = useMemo(() => tryParseJsonValue(value), [value]);
  const [viewMode, setViewMode] = useState<"tree" | "raw">(parsedState.valid ? "tree" : "raw");
  const [collapsedPaths, setCollapsedPaths] = useState<Set<string>>(() =>
    parsedState.valid ? collectDefaultCollapsedPaths(parsedState.data) : new Set(),
  );
  const wasEmptyRef = useRef(value.trim() === "");

  useEffect(() => {
    const isNowEmpty = value.trim() === "";
    if (!parsedState.valid) {
      setViewMode("raw");
    } else {
      if (wasEmptyRef.current && !isNowEmpty) {
        setViewMode("tree");
      }
      setCollapsedPaths(collectDefaultCollapsedPaths(parsedState.data));
    }
    wasEmptyRef.current = isNowEmpty;
  }, [parsedState, value]);

  const rawTextForDisplay = parsedState.valid ? parsedState.formatted : value;
  const adaptiveLineCount = useMemo(() => {
    const lineCount = value ? value.split(/\r?\n/).length : 4;
    return Math.min(22, Math.max(4, lineCount));
  }, [value]);

  function handleTogglePath(path: string) {
    setCollapsedPaths((prev) => {
      const next = new Set(prev);
      if (next.has(path)) {
        next.delete(path);
      } else {
        next.add(path);
      }
      return next;
    });
  }

  function handleExpandAll() {
    setCollapsedPaths(new Set());
  }

  function handleCollapseAll() {
    if (!parsedState.valid) {
      return;
    }
    const all = collectContainerPaths(parsedState.data);
    setCollapsedPaths(new Set(all.filter((p) => p !== "$")));
  }

  return (
    <div
      className={cn(
        "flex min-w-0 max-w-full flex-col gap-2 overflow-hidden rounded-lg border border-border bg-card p-3",
        className,
      )}
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex min-w-0 items-center gap-2">
          <h3 className="text-xs font-medium text-secondary-foreground">{title}</h3>
          {parsedState.valid ? (
            <span className="text-xs tabular-nums text-muted-foreground">
              {rawTextForDisplay.split("\n").length} lines
            </span>
          ) : (
            <span className="text-xs font-medium text-destructive">Syntax error</span>
          )}
        </div>

        <div className="flex flex-wrap items-center gap-1">
          <div
            className="inline-flex rounded-md border border-border bg-surface-raised p-1"
            role="group"
            aria-label="JSON view mode"
          >
            <button
              type="button"
              disabled={!parsedState.valid}
              aria-pressed={viewMode === "tree"}
              onClick={() => setViewMode("tree")}
              className={cn(
                "tt-transition-action inline-flex items-center gap-1 rounded-sm px-2 py-0 text-xs font-medium disabled:opacity-50",
                viewMode === "tree"
                  ? "bg-card text-foreground"
                  : "text-secondary-foreground hover:text-foreground",
              )}
            >
              <ListTree className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
              <span>Tree</span>
            </button>
            <button
              type="button"
              aria-pressed={viewMode === "raw"}
              onClick={() => setViewMode("raw")}
              className={cn(
                "tt-transition-action inline-flex items-center gap-1 rounded-sm px-2 py-0 text-xs font-medium",
                viewMode === "raw"
                  ? "bg-card text-foreground"
                  : "text-secondary-foreground hover:text-foreground",
              )}
            >
              <Code2 className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
              <span>{editable ? "Edit raw" : "Raw"}</span>
            </button>
          </div>

          {viewMode === "tree" && parsedState.valid ? (
            <>
              <Button type="button" size="xs" variant="outline" onClick={handleExpandAll}>
                Expand all
              </Button>
              <Button type="button" size="xs" variant="outline" onClick={handleCollapseAll}>
                Collapse
              </Button>
            </>
          ) : null}

          {editable && onChange && parsedState.valid ? (
            <Button
              type="button"
              size="xs"
              variant="outline"
              onClick={() => onChange(parsedState.formatted)}
            >
              Format
            </Button>
          ) : null}

          <CopyButton
            value={rawTextForDisplay}
            label="Copy JSON"
            ariaLabel="Copy formatted JSON"
          />
        </div>
      </div>

      {!parsedState.valid ? (
        <p role="alert" className="text-xs text-destructive">
          Could not parse JSON ({parsedState.error}). Switch to {editable ? "Edit raw" : "Raw"} to inspect.
        </p>
      ) : null}

      {viewMode === "tree" && parsedState.valid ? (
        <div
          aria-label="Formatted JSON tree view"
          className="tt-rubberband-scroll min-w-0 max-w-full max-h-lines-table overflow-y-auto overflow-x-auto rounded-md border border-border bg-surface-raised p-3 font-mono text-xs text-foreground"
        >
          <JsonTreeNode
            keyName={null}
            value={parsedState.data}
            path="$"
            collapsed={collapsedPaths}
            onToggle={handleTogglePath}
            isLast
          />
        </div>
      ) : editable && onChange ? (
        <textarea
          id={textareaId}
          aria-label="Extracted JSON (editable)"
          rows={adaptiveLineCount}
          value={value}
          onChange={(event) => onChange(event.target.value)}
          className="tt-rubberband-scroll min-w-0 max-w-full max-h-lines-table w-full overflow-x-auto rounded-md border border-input bg-input-bg p-3 font-mono text-xs leading-relaxed text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
        />
      ) : (
        <pre
          aria-label="Formatted raw JSON"
          className="tt-rubberband-scroll min-w-0 max-w-full max-h-lines-table overflow-y-auto overflow-x-auto whitespace-pre-wrap break-all [overflow-wrap:anywhere] rounded-md border border-border bg-surface-raised p-3 font-mono text-xs leading-relaxed text-foreground"
        >
          {rawTextForDisplay}
        </pre>
      )}
    </div>
  );
}
