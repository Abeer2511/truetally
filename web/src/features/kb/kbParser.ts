export type KbBlock =
  | { type: "heading"; level: 2 | 3 | 4; text: string }
  | { type: "paragraph"; text: string }
  | { type: "list"; ordered: boolean; items: string[] }
  | { type: "code"; language: string | null; text: string }
  | { type: "divider" };

export interface KbArticle {
  id: string;
  title: string;
  category: string;
  tags: string[];
  searchText: string;
  blocks: KbBlock[];
}

const rawKbFiles = import.meta.glob("../../../../KnowledgeBase/*.md", {
  query: "?raw",
  import: "default",
  eager: true,
}) as Record<string, string>;

export function parseKbMarkdown(id: string, rawMarkdown: string): KbArticle {
  const normalized = rawMarkdown.replace(/\r\n/g, "\n").replace(/\r/g, "\n");
  const lines = normalized.split("\n");

  let title = id;
  let category = "General";
  let tags: string[] = [];
  let cursor = 0;

  while (cursor < lines.length) {
    const trimmed = lines[cursor].trim();
    if (trimmed.length === 0) {
      cursor += 1;
      continue;
    }

    if (trimmed.startsWith("# ")) {
      title = trimmed.slice(2).trim();
      cursor += 1;
      break;
    }

    break;
  }

  while (cursor < lines.length) {
    const trimmed = lines[cursor].trim();
    if (trimmed.length === 0) {
      cursor += 1;
      continue;
    }

    if (/^Category:\s*/i.test(trimmed)) {
      category = trimmed.replace(/^Category:\s*/i, "").trim() || "General";
      cursor += 1;
      continue;
    }

    if (/^Tags:\s*/i.test(trimmed)) {
      tags = trimmed
        .replace(/^Tags:\s*/i, "")
        .split(",")
        .map((t) => t.trim())
        .filter((t) => t.length > 0);
      cursor += 1;
      continue;
    }

    break;
  }

  const blocks = parseBlocks(lines.slice(cursor));
  const searchText = [title, category, tags.join(" "), lines.slice(cursor).join(" ")]
    .join(" ")
    .toLowerCase();

  return {
    id,
    title,
    category,
    tags,
    searchText,
    blocks,
  };
}

function parseBlocks(lines: string[]): KbBlock[] {
  const blocks: KbBlock[] = [];
  let idx = 0;

  while (idx < lines.length) {
    const line = lines[idx];
    const trimmed = line.trim();

    if (trimmed.length === 0) {
      idx += 1;
      continue;
    }

    if (/^---+$/.test(trimmed)) {
      blocks.push({ type: "divider" });
      idx += 1;
      continue;
    }

    const fenceMatch = /^```(\S*)\s*$/.exec(trimmed);
    if (fenceMatch) {
      const language = fenceMatch[1] || null;
      const codeLines: string[] = [];
      idx += 1;
      while (idx < lines.length && !/^```\s*$/.test(lines[idx].trim())) {
        codeLines.push(lines[idx]);
        idx += 1;
      }
      if (idx < lines.length) {
        idx += 1;
      }
      blocks.push({ type: "code", language, text: codeLines.join("\n") });
      continue;
    }

    const headingMatch = /^(#{2,4})\s+(.+)$/.exec(trimmed);
    if (headingMatch) {
      const level = headingMatch[1].length as 2 | 3 | 4;
      blocks.push({ type: "heading", level, text: headingMatch[2].trim() });
      idx += 1;
      continue;
    }

    if (/^[-*]\s+/.test(trimmed)) {
      const items: string[] = [];
      while (idx < lines.length) {
        const cur = lines[idx].trim();
        if (/^[-*]\s+/.test(cur)) {
          items.push(cur.replace(/^[-*]\s+/, "").trim());
          idx += 1;
        } else if (cur.length > 0 && !/^(#{2,4}\s+|---+$|\d+\.\s+)/.test(cur) && items.length > 0) {
          items[items.length - 1] = `${items[items.length - 1]} ${cur}`;
          idx += 1;
        } else {
          break;
        }
      }
      blocks.push({ type: "list", ordered: false, items });
      continue;
    }

    if (/^\d+\.\s+/.test(trimmed)) {
      const items: string[] = [];
      while (idx < lines.length) {
        const cur = lines[idx].trim();
        if (/^\d+\.\s+/.test(cur)) {
          items.push(cur.replace(/^\d+\.\s+/, "").trim());
          idx += 1;
        } else if (
          cur.length > 0 &&
          !/^(#{2,4}\s+|---+$|[-*]\s+)/.test(cur) &&
          lines[idx].startsWith(" ") &&
          items.length > 0
        ) {
          items[items.length - 1] = `${items[items.length - 1]} ${cur}`;
          idx += 1;
        } else {
          break;
        }
      }
      blocks.push({ type: "list", ordered: true, items });
      continue;
    }

    const paraLines: string[] = [];
    while (idx < lines.length) {
      const cur = lines[idx].trim();
      if (
        cur.length === 0 ||
        /^---+$/.test(cur) ||
        /^```/.test(cur) ||
        /^#{2,4}\s+/.test(cur) ||
        /^[-*]\s+/.test(cur) ||
        /^\d+\.\s+/.test(cur)
      ) {
        break;
      }
      paraLines.push(cur);
      idx += 1;
    }
    if (paraLines.length > 0) {
      blocks.push({ type: "paragraph", text: paraLines.join(" ") });
    }
  }

  return blocks;
}

export function loadKnowledgeBaseArticles(): KbArticle[] {
  return Object.entries(rawKbFiles)
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([filePath, content]) => {
      const fileName = filePath.split("/").pop() ?? filePath;
      const id = fileName.replace(/\.md$/i, "");
      return parseKbMarkdown(id, content);
    });
}
