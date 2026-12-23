import { Fragment, useMemo, useState, type ReactNode } from "react";
import { BookMarked, Search } from "lucide-react";
import { cn } from "@/lib/utils";
import { CopyButton } from "@/ui/copy-button";
import { StatusBadge } from "@/ui/status-badge";
import { loadKnowledgeBaseArticles, type KbArticle, type KbBlock } from "./kbParser";
import { PdfUnlockHelper } from "./PdfUnlockHelper";

const INLINE_TOKEN_REGEX = /(`[^`]+`|\*\*[^*]+\*\*|\*[^*]+\*)/g;

function renderInlineMarkdown(text: string): ReactNode[] {
  const parts = text.split(INLINE_TOKEN_REGEX);
  return parts.map((part, idx) => {
    if (part.startsWith("`") && part.endsWith("`") && part.length >= 2) {
      return (
        <code
          key={idx}
          className="rounded-sm bg-surface-raised px-1 py-0 font-mono text-xs text-foreground"
        >
          {part.slice(1, -1)}
        </code>
      );
    }

    if (part.startsWith("**") && part.endsWith("**") && part.length >= 4) {
      return (
        <strong key={idx} className="font-semibold text-foreground">
          {renderInlineMarkdown(part.slice(2, -2))}
        </strong>
      );
    }

    if (part.startsWith("*") && part.endsWith("*") && part.length >= 2) {
      return (
        <span key={idx} className="font-medium text-foreground">
          {part.slice(1, -1)}
        </span>
      );
    }

    return <Fragment key={idx}>{part}</Fragment>;
  });
}

function renderBlock(block: KbBlock, idx: number) {
  switch (block.type) {
    case "divider":
      return <hr key={idx} className="my-2 border-border" />;
    case "heading":
      if (block.level === 2) {
        return (
          <h3 key={idx} className="mt-2 text-base font-medium text-foreground">
            {renderInlineMarkdown(block.text)}
          </h3>
        );
      }
      if (block.level === 3) {
        return (
          <h4 key={idx} className="mt-2 text-sm font-medium text-foreground">
            {renderInlineMarkdown(block.text)}
          </h4>
        );
      }
      return (
        <h5 key={idx} className="mt-1 text-xs font-medium text-foreground">
          {renderInlineMarkdown(block.text)}
        </h5>
      );
    case "paragraph":
      return (
        <p key={idx} className="text-sm leading-relaxed text-secondary-foreground">
          {renderInlineMarkdown(block.text)}
        </p>
      );
    case "code":
      return (
        <div
          key={idx}
          className="min-w-0 overflow-hidden rounded-md border border-border bg-surface-raised"
        >
          <div className="flex items-center justify-between gap-2 border-b border-border bg-card px-3 py-1">
            <span className="font-mono text-xs text-muted-foreground">
              {block.language ?? "text"}
            </span>
            <CopyButton
              value={block.text}
              label="Copy"
              ariaLabel="Copy code snippet"
              variant="ghost"
            />
          </div>
          <pre className="overflow-x-auto p-3 font-mono text-xs leading-relaxed text-foreground">
            <code data-language={block.language ?? undefined}>{block.text}</code>
          </pre>
        </div>
      );
    case "list":
      if (block.ordered) {
        return (
          <ol
            key={idx}
            className="list-decimal space-y-1.5 pl-5 text-sm leading-relaxed text-secondary-foreground"
          >
            {block.items.map((item, itemIdx) => (
              <li key={itemIdx}>{renderInlineMarkdown(item)}</li>
            ))}
          </ol>
        );
      }
      return (
        <ul
          key={idx}
          className="list-disc space-y-1.5 pl-5 text-sm leading-relaxed text-secondary-foreground"
        >
          {block.items.map((item, itemIdx) => (
            <li key={itemIdx}>{renderInlineMarkdown(item)}</li>
          ))}
        </ul>
      );
  }
}

export function KnowledgeBasePage({
  articles: injectedArticles,
}: {
  articles?: KbArticle[];
} = {}) {
  const articles = useMemo(
    () => injectedArticles ?? loadKnowledgeBaseArticles(),
    [injectedArticles],
  );

  const [searchQuery, setSearchQuery] = useState("");
  const [selectedCategory, setSelectedCategory] = useState<string>("All");
  const [selectedId, setSelectedId] = useState<string | null>(articles[0]?.id ?? null);

  const categories = useMemo(() => {
    const unique = Array.from(new Set(articles.map((a) => a.category)));
    return ["All", ...unique];
  }, [articles]);

  const filteredArticles = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    return articles.filter((article) => {
      if (selectedCategory !== "All" && article.category !== selectedCategory) {
        return false;
      }
      if (!q) {
        return true;
      }
      return article.searchText.includes(q);
    });
  }, [articles, searchQuery, selectedCategory]);

  const activeArticle =
    filteredArticles.find((a) => a.id === selectedId) ?? filteredArticles[0] ?? null;

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-title font-medium text-foreground">Knowledge base</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Answers to common labelling, deposit split, transfer pairing, and INDmoney import questions.
          </p>
        </div>
        <div className="flex items-center gap-2 rounded-lg border border-border bg-card px-3 py-2 text-xs text-secondary-foreground">
          <BookMarked className="size-icon-sm text-primary" aria-hidden="true" />
          <span className="tabular-nums">{articles.length} guides</span>
        </div>
      </header>

      <section className="tt-glass-card flex flex-col gap-3 rounded-xl border border-border p-4">
        <div className="relative">
          <Search
            className="pointer-events-none absolute left-3 top-1/2 size-icon-sm -translate-y-1/2 text-muted-foreground"
            aria-hidden="true"
          />
          <input
            type="search"
            aria-label="Search knowledge base"
            value={searchQuery}
            onChange={(event) => setSearchQuery(event.target.value)}
            placeholder="Search questions, tags, or topics (e.g. RD, pair, LRS, reversal)..."
            className="h-nav-row w-full rounded-md border border-input bg-input-bg pl-10 pr-3 text-sm text-foreground placeholder:text-muted-foreground"
          />
        </div>

        <div className="flex flex-wrap gap-2" role="group" aria-label="Filter by topic">
          {categories.map((category) => {
            const isSelected = selectedCategory === category;
            return (
              <button
                key={category}
                type="button"
                aria-pressed={isSelected}
                onClick={() => setSelectedCategory(category)}
                className={cn(
                  "rounded-md border px-3 py-1 text-xs font-medium transition-colors",
                  isSelected
                    ? "border-primary bg-primary-soft text-primary"
                    : "border-border bg-background text-secondary-foreground hover:bg-surface-raised hover:text-foreground",
                )}
              >
                {category}
              </button>
            );
          })}
        </div>
      </section>

      {filteredArticles.length === 0 ? (
        <section className="rounded-lg border border-border bg-card p-6 text-sm text-muted-foreground">
          No matching knowledge base entries found. Clear your search or switch the topic filter.
        </section>
      ) : (
        <div className="grid grid-cols-1 gap-6 lg:grid-cols-3">
          <aside className="flex flex-col gap-2" aria-label="Knowledge base questions">
            {filteredArticles.map((article) => {
              const isActive = activeArticle?.id === article.id;
              return (
                <button
                  key={article.id}
                  type="button"
                  aria-current={isActive ? "true" : undefined}
                  onClick={() => setSelectedId(article.id)}
                  className={cn(
                    "tt-transition-action flex flex-col items-start gap-2 rounded-xl border p-4 text-left",
                    isActive
                      ? "border-primary bg-primary-soft"
                      : "tt-glass-card border-border hover:bg-surface-raised",
                  )}
                >
                  <StatusBadge tone={isActive ? "info" : "neutral"} label={article.category} />
                  <span className="text-sm font-medium text-foreground">{article.title}</span>
                </button>
              );
            })}
          </aside>

          {activeArticle ? (
            <article className="tt-glass-card flex flex-col gap-4 rounded-xl border border-border p-6 lg:col-span-2">
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-border pb-4">
                <div>
                  <StatusBadge tone="info" label={activeArticle.category} />
                  <h2 className="mt-2 text-base font-medium text-foreground">{activeArticle.title}</h2>
                </div>
              </div>

              <div className="flex flex-col gap-3">
                {activeArticle.id === "10-unlocking-password-protected-pdfs" ? (
                  <PdfUnlockHelper />
                ) : null}
                {activeArticle.blocks.map((block, idx) => renderBlock(block, idx))}
              </div>

              {activeArticle.tags.length > 0 ? (
                <div className="flex flex-wrap gap-2 border-t border-border pt-4">
                  {activeArticle.tags.map((tag) => (
                    <span
                      key={tag}
                      className="rounded-sm bg-surface-raised px-2 py-0 text-xs text-muted-foreground"
                    >
                      #{tag}
                    </span>
                  ))}
                </div>
              ) : null}
            </article>
          ) : null}
        </div>
      )}
    </div>
  );
}
