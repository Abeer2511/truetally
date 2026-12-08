import { useEffect, useRef, useState } from "react";
import { NavLink, Link, Outlet } from "react-router";
import { useQuery } from "@tanstack/react-query";
import {
  BookOpen,
  CalendarRange,
  ChevronLeft,
  ChevronRight,
  HeartPulse,
  Inbox,
  Landmark,
  LayoutDashboard,
  Lock,
  Menu,
  Upload,
  X,
} from "lucide-react";
import { fetchHealth } from "@/api/client";
import { useLockMutation } from "@/features/auth/useSession";
import {
  buildYearMonthOptions,
  formatTimestamp,
  formatYearMonthLabel,
  shiftYearMonth,
} from "@/lib/dates";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { useSelectedMonth } from "./MonthContext";

const NAV_ITEMS = [
  { to: "/", label: "Dashboard", icon: LayoutDashboard, end: true },
  { to: "/import", label: "Import", icon: Upload, end: false },
  { to: "/review", label: "Review", icon: Inbox, end: false },
  { to: "/ledger", label: "Ledger", icon: BookOpen, end: false },
  { to: "/accounts", label: "Accounts", icon: Landmark, end: false },
  { to: "/months", label: "Months", icon: CalendarRange, end: false },
  { to: "/health", label: "Health", icon: HeartPulse, end: false },
] as const;

export function AppShell() {
  const [drawerOpen, setDrawerOpen] = useState(false);
  const menuButtonRef = useRef<HTMLButtonElement | null>(null);
  const closeDrawerButtonRef = useRef<HTMLButtonElement | null>(null);

  const { selectedMonth, setSelectedMonth } = useSelectedMonth();
  const monthOptions = buildYearMonthOptions(selectedMonth);
  const lockMutation = useLockMutation();

  const healthQuery = useQuery({
    queryKey: ["health"],
    queryFn: fetchHealth,
    retry: false,
  });

  useEffect(() => {
    if (!drawerOpen) {
      return;
    }

    closeDrawerButtonRef.current?.focus();

    function handleKeyDown(event: KeyboardEvent) {
      if (event.key === "Escape") {
        setDrawerOpen(false);
        menuButtonRef.current?.focus();
      }
    }

    window.addEventListener("keydown", handleKeyDown);
    return () => {
      window.removeEventListener("keydown", handleKeyDown);
    };
  }, [drawerOpen]);

  const hasHealthIssue =
    healthQuery.data?.components.some((component) => component.status !== "ok") ?? false;

  const lastImportText = healthQuery.isLoading
    ? "Checking..."
    : healthQuery.isError
      ? "Unavailable"
      : formatTimestamp(healthQuery.data?.lastImportAt);

  const lastBackupText = healthQuery.isLoading
    ? "Checking..."
    : healthQuery.isError
      ? "Unavailable"
      : formatTimestamp(healthQuery.data?.lastBackupAt);

  function renderNavLinks(onNavigate?: () => void) {
    return (
      <nav aria-label="Primary" className="flex flex-col gap-1">
        {NAV_ITEMS.map(({ to, label, icon: Icon, end }) => (
          <NavLink
            key={to}
            to={to}
            end={end}
            onClick={onNavigate}
            className={({ isActive }) =>
              cn(
                "tt-transition-action flex h-nav-row items-center gap-2 rounded-md px-3 text-sm outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                isActive
                  ? "bg-primary-soft font-medium text-primary"
                  : "text-secondary-foreground hover:bg-surface-raised hover:text-foreground",
              )
            }
          >
            <span className="flex size-icon-box shrink-0 items-center justify-center">
              <Icon className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
            </span>
            <span className="flex-1 truncate">{label}</span>
            {to === "/health" && hasHealthIssue ? (
              <span className="rounded-sm bg-warning-soft px-2 py-0 text-xs font-medium text-warning">
                Check
              </span>
            ) : null}
          </NavLink>
        ))}
      </nav>
    );
  }

  return (
    <div className="flex min-h-screen bg-background text-foreground">
      {/* Desktop sidebar */}
      <aside className="hidden w-sidebar shrink-0 flex-col border-r border-border bg-card lg:flex">
        <div className="flex h-topbar items-center border-b border-border px-4">
          <Link
            to="/"
            className="flex items-center gap-2 text-base font-semibold text-foreground outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
          >
            <span>TrueTally</span>
          </Link>
        </div>
        <div className="flex-1 p-4">{renderNavLinks()}</div>
      </aside>

      {/* Narrow-viewport drawer */}
      {drawerOpen ? (
        <div className="fixed inset-0 z-40 flex lg:hidden" role="dialog" aria-modal="true" aria-label="Navigation">
          <div
            className="fixed inset-0 bg-backdrop"
            onClick={() => {
              setDrawerOpen(false);
              menuButtonRef.current?.focus();
            }}
            aria-hidden="true"
          />
          <aside className="tt-transition-disclosure relative z-10 flex w-sidebar max-w-full flex-col border-r border-border bg-card">
            <div className="flex h-topbar items-center justify-between border-b border-border px-4">
              <span className="text-base font-semibold text-foreground">TrueTally</span>
              <Button
                ref={closeDrawerButtonRef}
                type="button"
                variant="ghost"
                size="icon"
                aria-label="Close navigation"
                onClick={() => {
                  setDrawerOpen(false);
                  menuButtonRef.current?.focus();
                }}
              >
                <X className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
              </Button>
            </div>
            <div className="flex-1 p-4">{renderNavLinks(() => setDrawerOpen(false))}</div>
          </aside>
        </div>
      ) : null}

      <div className="flex min-w-0 flex-1 flex-col">
        {/* Top bar */}
        <header className="flex min-h-topbar flex-wrap items-center justify-between gap-3 border-b border-border bg-card px-4 py-2 lg:px-6">
          <div className="flex items-center gap-3">
            <Button
              ref={menuButtonRef}
              type="button"
              variant="outline"
              size="icon"
              className="lg:hidden"
              aria-label="Open navigation"
              aria-expanded={drawerOpen}
              onClick={() => setDrawerOpen(true)}
            >
              <Menu className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
            </Button>

            <div className="flex items-center gap-1" role="group" aria-label="Month picker">
              <Button
                type="button"
                variant="outline"
                size="icon"
                aria-label="Previous month"
                onClick={() => setSelectedMonth(shiftYearMonth(selectedMonth, -1))}
              >
                <ChevronLeft className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
              </Button>
              <select
                aria-label="Selected month"
                value={selectedMonth}
                onChange={(event) => setSelectedMonth(event.target.value)}
                className="tt-transition-action h-8 rounded-md border border-border bg-card px-3 text-sm font-medium text-foreground outline-none focus-visible:border-primary focus-visible:ring-2 focus-visible:ring-primary/30"
              >
                {monthOptions.map((month) => (
                  <option key={month} value={month}>
                    {formatYearMonthLabel(month)}
                  </option>
                ))}
              </select>
              <Button
                type="button"
                variant="outline"
                size="icon"
                aria-label="Next month"
                onClick={() => setSelectedMonth(shiftYearMonth(selectedMonth, 1))}
              >
                <ChevronRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
              </Button>
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-4 text-xs text-secondary-foreground">
            <div className="flex items-center gap-1">
              <span className="text-muted-foreground">Last import:</span>
              <span className="font-medium text-foreground tabular-nums">{lastImportText}</span>
            </div>
            <Link
              to="/health"
              className="tt-transition-action flex items-center gap-1 rounded-sm px-1 py-1 outline-none hover:bg-surface-raised focus-visible:ring-2 focus-visible:ring-primary/30"
            >
              <span className="text-muted-foreground">Last backup:</span>
              <span className="font-medium text-foreground tabular-nums">{lastBackupText}</span>
            </Link>
            <Button
              type="button"
              variant="outline"
              size="sm"
              disabled={lockMutation.isPending}
              onClick={() => {
                void lockMutation.mutateAsync();
              }}
            >
              <Lock className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
              <span>{lockMutation.isPending ? "Locking..." : "Lock"}</span>
            </Button>
          </div>
        </header>

        {/* Main page area */}
        <main className="mx-auto w-full max-w-page flex-1 p-6">
          <Outlet />
        </main>
      </div>
    </div>
  );
}
