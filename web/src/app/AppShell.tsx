import { useRef, useState } from "react";
import { Link, NavLink, Outlet, useLocation } from "react-router";
import { useQuery } from "@tanstack/react-query";
import { LayoutGroup, motion, useReducedMotion } from "motion/react";
import {
  BookMarked,
  BookOpen,
  CalendarRange,
  HeartPulse,
  Inbox,
  Landmark,
  LayoutDashboard,
  Lock,
  Menu,
  MessageSquareText,
  Settings,
  TrendingUp,
  Upload,
  Users,
  Wallet,
} from "lucide-react";
import { fetchHealth } from "@/api/client";
import { useLockMutation } from "@/features/auth/useSession";
import { KbChatDrawer, type ChatTurn } from "@/features/kb/KbChatDrawer";
import { formatTimestamp } from "@/lib/dates";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { Drawer } from "@/ui/dialog";
import { Guilloche } from "@/ui/guilloche";
import { TT_DURATION_ACTION_S, TT_DURATION_REVEAL_S, TT_EASE } from "@/ui/motion-tokens";
import { useSelectedMonth } from "./MonthContext";
import { MonthYearPicker } from "./MonthYearPicker";
import { ShellProvider } from "./ShellContext";

const NAV_GROUPS = [
  {
    id: "everyday",
    label: "Everyday",
    items: [
      { to: "/", label: "Dashboard", icon: LayoutDashboard, end: true },
      { to: "/import", label: "Import", icon: Upload, end: false },
      { to: "/review", label: "Review", icon: Inbox, end: false },
      { to: "/ledger", label: "Ledger", icon: BookOpen, end: false },
      { to: "/months", label: "Months", icon: CalendarRange, end: false },
    ],
  },
  {
    id: "portfolio",
    label: "Portfolio",
    items: [
      { to: "/accounts", label: "Accounts", icon: Landmark, end: false },
      { to: "/investments", label: "Investments", icon: TrendingUp, end: false },
      { to: "/net-worth", label: "Net worth", icon: Wallet, end: false },
      { to: "/loans", label: "Loan parties", icon: Users, end: false },
    ],
  },
  {
    id: "system",
    label: "System",
    items: [
      { to: "/health", label: "Health", icon: HeartPulse, end: false },
      { to: "/kb", label: "Knowledge base", icon: BookMarked, end: false },
      { to: "/settings", label: "Settings", icon: Settings, end: false },
    ],
  },
] as const;

export function AppShell() {
  const [drawerOpen, setDrawerOpen] = useState(false);
  const [kbChatOpen, setKbChatOpen] = useState(false);
  const [kbChatTurns, setKbChatTurns] = useState<ChatTurn[]>([]);
  const menuButtonRef = useRef<HTMLButtonElement | null>(null);
  const askKbButtonRef = useRef<HTMLButtonElement | null>(null);

  const location = useLocation();
  const reducedMotion = useReducedMotion();
  const { selectedMonth, setSelectedMonth } = useSelectedMonth();
  const lockMutation = useLockMutation();

  const healthQuery = useQuery({
    queryKey: ["health"],
    queryFn: fetchHealth,
    retry: false,
  });

  const hasHealthIssue =
    healthQuery.data?.components.some((component) => component.status !== "ok") ?? false;
  const lastImportAt = healthQuery.data?.lastImportAt ?? null;
  const lastBackupAt = healthQuery.data?.lastBackupAt ?? null;

  function renderNavLinks(scopeId: string, onNavigate?: () => void) {
    return (
      <LayoutGroup id={scopeId}>
        <nav aria-label="Primary" className="flex flex-col">
          {NAV_GROUPS.map((group, groupIndex) => (
            <div key={group.id} className={cn(groupIndex > 0 && "mt-6")}>
              <p className="mb-2 px-3 text-xs font-medium text-muted-foreground">
                {group.label}
              </p>
              <div className="flex flex-col gap-1">
                {group.items.map(({ to, label, icon: Icon, end }) => (
                  <NavLink
                    key={to}
                    to={to}
                    end={end}
                    onClick={onNavigate}
                    className={({ isActive }) =>
                      cn(
                        "tt-transition-action relative flex h-nav-row items-center gap-2 rounded-md px-3 text-sm outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                        isActive
                          ? "font-medium text-vault-foreground"
                          : "text-secondary-foreground hover:bg-surface-raised hover:text-foreground",
                      )
                    }
                  >
                    {({ isActive }) => (
                      <>
                        {isActive ? (
                          <motion.span
                            layoutId="tt-sidebar-pill"
                            aria-hidden="true"
                            transition={
                              reducedMotion
                                ? { duration: 0 }
                                : { duration: TT_DURATION_ACTION_S, ease: TT_EASE }
                            }
                            className="absolute inset-0 rounded-md bg-vault"
                          />
                        ) : null}
                        <span className="relative z-10 flex size-icon-box shrink-0 items-center justify-center">
                          <Icon className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                        </span>
                        <span className="relative z-10 flex-1 truncate">{label}</span>
                        {to === "/health" && hasHealthIssue ? (
                          <span className="relative z-10 rounded-sm bg-warning-soft px-2 py-0 text-xs font-medium text-warning">
                            Attention
                          </span>
                        ) : null}
                        {isActive ? (
                          <span
                            aria-hidden="true"
                            className="relative z-10 size-2 shrink-0 rounded-full bg-vault-accent"
                          />
                        ) : null}
                      </>
                    )}
                  </NavLink>
                ))}
              </div>
            </div>
          ))}
        </nav>
      </LayoutGroup>
    );
  }

  return (
    <ShellProvider>
      <div className="flex min-h-screen text-foreground">
        {/* Desktop sidebar */}
        <aside className="tt-sidebar-surface sticky top-0 hidden h-screen w-sidebar shrink-0 flex-col border-r border-border lg:flex">
        <div className="flex h-topbar items-center border-b border-border px-4">
          <Link
            to="/"
            className="flex items-center gap-2 text-base font-semibold text-foreground outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
          >
            <span className="flex size-8 items-center justify-center rounded-md bg-vault text-vault-accent">
              <Guilloche variant="mark" className="size-6" />
            </span>
            <span>TrueTally</span>
          </Link>
        </div>
        <div className="tt-rubberband-scroll flex-1 overflow-y-auto p-4">
          {renderNavLinks("desktop-nav")}
        </div>
      </aside>

      {/* Narrow-viewport drawer */}
      <Drawer
        open={drawerOpen}
        onClose={() => setDrawerOpen(false)}
        title="TrueTally"
        side="left"
        closeLabel="Close navigation"
        returnFocusRef={menuButtonRef}
        className="w-sidebar max-w-full lg:hidden"
      >
        {renderNavLinks("mobile-nav", () => setDrawerOpen(false))}
      </Drawer>

      <div className="flex min-w-0 flex-1 flex-col">
        {/* Sticky top bar */}
        <header className="tt-topbar-surface sticky top-0 z-30 flex min-h-topbar flex-wrap items-center justify-between gap-3 border-b border-border px-4 py-2 lg:px-6">
          <div className="flex flex-wrap items-center gap-3">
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
            <MonthYearPicker value={selectedMonth} onChange={setSelectedMonth} />
          </div>

          <div className="flex flex-wrap items-center gap-2 sm:gap-3">
            {healthQuery.data ? (
              <div className="hidden items-center gap-2 text-xs text-muted-foreground xl:flex">
                <Link
                  to="/import"
                  className="tt-transition-action rounded-md px-2 py-1 hover:bg-surface-raised hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
                >
                  <span>Last import: </span>
                  <span className="font-medium text-secondary-foreground tabular-nums">
                    {lastImportAt ? formatTimestamp(lastImportAt) : "None yet"}
                  </span>
                </Link>
                <span className="text-border" aria-hidden="true">
                  |
                </span>
                <Link
                  to="/health"
                  className={cn(
                    "tt-transition-action rounded-md px-2 py-1 hover:bg-surface-raised focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                    lastBackupAt ? "hover:text-foreground" : "text-warning",
                  )}
                >
                  <span>Last backup: </span>
                  <span
                    className={cn(
                      "font-medium tabular-nums",
                      lastBackupAt ? "text-secondary-foreground" : "text-warning",
                    )}
                  >
                    {lastBackupAt ? formatTimestamp(lastBackupAt) : "None yet"}
                  </span>
                </Link>
              </div>
            ) : null}

            <Button
              ref={askKbButtonRef}
              type="button"
              variant="outline"
              size="sm"
              aria-expanded={kbChatOpen}
              onClick={() => setKbChatOpen(true)}
            >
              <MessageSquareText className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
              <span>Ask KB</span>
            </Button>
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
        <main className="mx-auto w-full max-w-page flex-1 p-4 sm:p-6">
          <motion.div
            key={location.pathname}
            initial={reducedMotion ? false : { opacity: 0, y: 6 }}
            animate={{ opacity: 1, y: 0 }}
            transition={{ duration: reducedMotion ? 0 : TT_DURATION_REVEAL_S, ease: TT_EASE }}
          >
            <Outlet />
          </motion.div>
        </main>
      </div>

      <KbChatDrawer
        open={kbChatOpen}
        onClose={() => setKbChatOpen(false)}
        turns={kbChatTurns}
        onTurnsChange={setKbChatTurns}
        returnFocusRef={askKbButtonRef}
      />
    </div>
    </ShellProvider>
  );
}
