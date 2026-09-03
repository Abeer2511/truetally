import React, { useState, useEffect } from 'react';
import { Outlet, useLocation, useNavigate } from 'react-router-dom';
import { Sidebar } from './Sidebar';
import { Menu, X, Plus, HelpCircle } from 'lucide-react';
import { Button } from '../ui/Button';
import { useCurrency, CurrencyCode } from '../../hooks/useCurrency';
import { WalkthroughModal } from '../onboarding/WalkthroughModal';

interface AppLayoutProps {
  onOpenAddTransaction?: () => void;
}

export const AppLayout: React.FC<AppLayoutProps> = ({ onOpenAddTransaction }) => {
  const [mobileMenuOpen, setMobileMenuOpen] = useState(false);
  const [walkthroughOpen, setWalkthroughOpen] = useState(false);
  const location = useLocation();
  const navigate = useNavigate();
  const { currency, setCurrency, currencies } = useCurrency();

  useEffect(() => {
    // Automatically open for first-time sign up / login
    const hasSeen = localStorage.getItem('truetally_onboarded');
    if (!hasSeen) {
      setWalkthroughOpen(true);
    }

    const handleCustomOpen = () => setWalkthroughOpen(true);
    window.addEventListener('truetally_open_walkthrough', handleCustomOpen);
    return () => window.removeEventListener('truetally_open_walkthrough', handleCustomOpen);
  }, []);

  const getPageTitle = () => {
    switch (location.pathname) {
      case '/dashboard':
        return 'Private Overview';
      case '/transactions':
        return 'General Ledger';
      case '/loans':
        return 'Loans & Interpersonal Netting';
      case '/import':
        return 'CSV Statement Import';
      case '/categories':
        return 'Classification Categories';
      case '/settings':
        return 'Private Settings';
      case '/style-guide':
        return 'Internal Design System';
      default:
        return 'Ledger';
    }
  };

  return (
    <div className="flex h-screen w-screen overflow-hidden bg-[#15130F] text-[#ECE4D3]">
      {/* Desktop Left Rail Nav */}
      <div className="hidden md:block shrink-0">
        <Sidebar />
      </div>

      {/* Mobile Drawer */}
      {mobileMenuOpen && (
        <div className="fixed inset-0 z-50 flex md:hidden">
          <div
            className="fixed inset-0 bg-black/70 backdrop-blur-xs"
            onClick={() => setMobileMenuOpen(false)}
          />
          <div className="relative z-10 w-64 max-w-[80vw] h-full shadow-2xl">
            <Sidebar onCloseMobile={() => setMobileMenuOpen(false)} />
          </div>
        </div>
      )}

      {/* Main Content Area */}
      <div className="flex-1 flex flex-col h-full overflow-hidden min-w-0">
        {/* Top Header */}
        <header className="h-16 shrink-0 border-b border-[rgba(236,228,211,0.08)] px-4 sm:px-8 flex items-center justify-between bg-[#15130F]/90 backdrop-blur-xs z-10">
          <div className="flex items-center gap-3">
            <button
              onClick={() => setMobileMenuOpen(!mobileMenuOpen)}
              className="md:hidden p-2 text-[rgba(236,228,211,0.7)] hover:text-[#ECE4D3] rounded"
              aria-label="Toggle navigation menu"
            >
              {mobileMenuOpen ? <X className="w-5 h-5" /> : <Menu className="w-5 h-5" />}
            </button>
            <div>
              <h1 className="font-serif text-lg sm:text-xl font-normal tracking-tight text-[#ECE4D3]">
                {getPageTitle()}
              </h1>
            </div>
          </div>

          <div className="flex items-center gap-2.5 sm:gap-3">
            {/* Quick Currency Switcher */}
            <div className="flex items-center gap-1.5 bg-[#181612] border border-[rgba(236,228,211,0.12)] rounded px-2.5 py-1.5 text-xs text-[#ECE4D3] hover:border-[rgba(194,164,104,0.4)] transition-colors">
              <span className="font-serif text-xs text-[#C2A468] font-semibold select-none">
                {currencies[currency].symbol}
              </span>
              <select
                value={currency}
                onChange={(e) => setCurrency(e.target.value as CurrencyCode)}
                className="bg-transparent text-xs text-[rgba(236,228,211,0.85)] focus:outline-none cursor-pointer font-sans"
                aria-label="Default Currency Selector"
              >
                <option value="INR" className="bg-[#181612] text-[#ECE4D3]">INR (₹)</option>
                <option value="USD" className="bg-[#181612] text-[#ECE4D3]">USD ($)</option>
                <option value="EUR" className="bg-[#181612] text-[#ECE4D3]">EUR (€)</option>
                <option value="GBP" className="bg-[#181612] text-[#ECE4D3]">GBP (£)</option>
              </select>
            </div>

            {/* Walkthrough Button */}
            <button
              onClick={() => setWalkthroughOpen(true)}
              title="Interactive App Walkthrough"
              className="flex items-center gap-1.5 px-2.5 py-1.5 rounded text-xs text-[rgba(236,228,211,0.7)] hover:text-[#ECE4D3] hover:bg-[rgba(236,228,211,0.06)] border border-[rgba(236,228,211,0.1)] hover:border-[rgba(194,164,104,0.3)] transition-colors cursor-pointer"
            >
              <HelpCircle className="w-3.5 h-3.5 text-[#C2A468]" />
              <span className="hidden md:inline">Tour</span>
            </button>

            <Button
              size="sm"
              variant="secondary"
              onClick={() => {
                if (onOpenAddTransaction) {
                  onOpenAddTransaction();
                } else {
                  navigate('/transactions?action=new');
                }
              }}
              className="text-xs"
            >
              <Plus className="w-3.5 h-3.5 mr-1 text-[#C2A468]" />
              <span className="hidden sm:inline">Record Transaction</span>
              <span className="sm:hidden">Record</span>
            </Button>
          </div>
        </header>

        {/* Scrollable View */}
        <main className="flex-1 overflow-y-auto p-4 sm:p-8 bg-[#15130F]">
          <div className="max-w-6xl mx-auto w-full">
            <Outlet />
          </div>
        </main>
      </div>

      {/* Interactive Onboarding Walkthrough */}
      <WalkthroughModal
        isOpen={walkthroughOpen}
        onClose={() => setWalkthroughOpen(false)}
      />
    </div>
  );
};
