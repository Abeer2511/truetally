import React from 'react';
import { NavLink } from 'react-router-dom';
import {
  LayoutDashboard,
  Receipt,
  ArrowLeftRight,
  FileSpreadsheet,
  Tag,
  Settings,
  Palette,
  LogOut,
} from 'lucide-react';
import { useAuth } from '../../hooks/useAuth';

interface SidebarProps {
  onCloseMobile?: () => void;
}

export const Sidebar: React.FC<SidebarProps> = ({ onCloseMobile }) => {
  const { user, logout } = useAuth();

  const navItems = [
    { to: '/dashboard', label: 'Dashboard', icon: LayoutDashboard },
    { to: '/transactions', label: 'Transactions', icon: Receipt },
    { to: '/loans', label: 'Loans & Netting', icon: ArrowLeftRight },
    { to: '/import', label: 'CSV Import', icon: FileSpreadsheet },
    { to: '/categories', label: 'Categories', icon: Tag },
    { to: '/settings', label: 'Settings', icon: Settings },
    { to: '/style-guide', label: 'Style Guide', icon: Palette },
  ];

  return (
    <aside className="w-64 h-full flex flex-col bg-[#14120E] border-r border-[rgba(236,228,211,0.08)] select-none">
      {/* Brand Header */}
      <div className="px-6 py-6 border-b border-[rgba(236,228,211,0.08)]">
        <div className="flex items-baseline gap-2.5">
          <span className="font-serif text-2xl font-bold tracking-tight text-[#ECE4D3]">
            truetally
          </span>
          <span className="text-[10px] uppercase font-sans tracking-widest text-[#C2A468] font-semibold px-1.5 py-0.5 rounded bg-[rgba(194,164,104,0.1)] border border-[rgba(194,164,104,0.2)]">
            Ledger
          </span>
        </div>
        <p className="text-[11px] text-[rgba(236,228,211,0.4)] mt-1 font-sans">
          Private Cashflow & Netting
        </p>
      </div>

      {/* Nav Items with generous vertical spacing */}
      <nav className="flex-1 px-3 py-6 space-y-1.5 overflow-y-auto" aria-label="Main Navigation">
        {navItems.map((item) => {
          const Icon = item.icon;
          return (
            <NavLink
              key={item.to}
              to={item.to}
              onClick={onCloseMobile}
              className={({ isActive }) =>
                `flex items-center gap-3.5 px-3.5 py-2.5 rounded text-xs font-sans font-medium transition-colors relative group ${
                  isActive
                    ? 'text-[#ECE4D3] bg-[rgba(194,164,104,0.08)] border-l-2 border-[#C2A468]'
                    : 'text-[rgba(236,228,211,0.6)] hover:text-[#ECE4D3] hover:bg-[rgba(236,228,211,0.04)]'
                }`
              }
            >
              {({ isActive }) => (
                <>
                  <Icon
                    className={`w-4 h-4 shrink-0 transition-colors ${
                      isActive
                        ? 'text-[#C2A468]'
                        : 'text-[rgba(236,228,211,0.45)] group-hover:text-[rgba(236,228,211,0.8)]'
                    }`}
                  />
                  <span className="tracking-wide">{item.label}</span>
                </>
              )}
            </NavLink>
          );
        })}
      </nav>

      {/* User / Session Footer */}
      <div className="p-4 border-t border-[rgba(236,228,211,0.08)] bg-[#12100C]">
        <div className="flex items-center justify-between">
          <div className="min-w-0 pr-2">
            <p className="text-xs font-medium text-[#ECE4D3] truncate">
              {user?.name || 'Julian Thorne'}
            </p>
            <p className="text-[11px] text-[rgba(236,228,211,0.4)] truncate">
              {user?.email || 'julian@thorne.capital'}
            </p>
          </div>
          <button
            onClick={logout}
            title="Sign out"
            className="p-1.5 text-[rgba(236,228,211,0.4)] hover:text-[#B87258] hover:bg-[rgba(156,91,68,0.1)] rounded transition-colors"
          >
            <LogOut className="w-3.5 h-3.5" />
          </button>
        </div>
      </div>
    </aside>
  );
};
