import { Link } from "react-router";
import { useSelectedMonth } from "@/app/MonthContext";
import { formatYearMonthLabel } from "@/lib/dates";

interface StagePlaceholderPageProps {
  title: string;
  stage: string;
  summary: string;
  showQuickLinks?: boolean;
}

export function StagePlaceholderPage({
  title,
  stage,
  summary,
  showQuickLinks = false,
}: StagePlaceholderPageProps) {
  const { selectedMonth } = useSelectedMonth();

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header>
        <h1 className="text-title font-medium text-foreground">{title}</h1>
        <p className="mt-1 text-sm text-secondary-foreground">
          Selected month: {formatYearMonthLabel(selectedMonth)}
        </p>
      </header>

      <section className="rounded-lg border border-border bg-card p-5">
        <p className="text-xs font-medium text-muted-foreground">{stage}</p>
        <p className="mt-2 text-sm text-secondary-foreground">{summary}</p>
        {showQuickLinks ? (
          <div className="mt-4 flex flex-wrap gap-4 text-sm">
            <Link to="/health" className="font-medium text-primary hover:underline">
              Check system health
            </Link>
            <Link to="/accounts" className="font-medium text-primary hover:underline">
              View accounts
            </Link>
          </div>
        ) : null}
      </section>
    </div>
  );
}
