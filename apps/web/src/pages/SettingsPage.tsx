import React, { useState } from 'react';
import { useAuth } from '../hooks/useAuth';
import { useMockData } from '../context/MockDataContext';
import { Card } from '../components/ui/Card';
import { Button } from '../components/ui/Button';
import { Input } from '../components/ui/Input';
import { Check, RotateCcw, LogOut } from 'lucide-react';

import { useCurrency, CurrencyCode } from '../hooks/useCurrency';

export const SettingsPage: React.FC = () => {
  const { user, updateUserProfile, logout } = useAuth();
  const { resetToSeedData } = useMockData();
  const { currency, setCurrency, currencies } = useCurrency();

  const [name, setName] = useState(user?.name || 'Julian Thorne');
  const [email, setEmail] = useState(user?.email || 'julian@thorne.capital');
  const [savedSuccess, setSavedSuccess] = useState(false);
  const [resetSuccess, setResetSuccess] = useState(false);

  const handleSaveProfile = (e: React.FormEvent) => {
    e.preventDefault();
    updateUserProfile({ name, email });
    setSavedSuccess(true);
    setTimeout(() => setSavedSuccess(false), 3000);
  };

  const handleResetData = () => {
    if (window.confirm('Reset all transactions, categories, and loan links back to initial seed data?')) {
      resetToSeedData();
      setResetSuccess(true);
      setTimeout(() => setResetSuccess(false), 3000);
    }
  };

  return (
    <div className="space-y-8 pb-16 max-w-3xl">
      {/* Header */}
      <div className="border-b border-[rgba(236,228,211,0.08)] pb-5">
        <h2 className="font-serif text-2xl font-normal text-[#ECE4D3] tracking-tight">
          Settings & Account
        </h2>
        <p className="text-xs text-[rgba(236,228,211,0.5)] mt-1 font-sans">
          Manage identity, session credentials, currency preferences, and mock fixture state.
        </p>
      </div>

      {/* Currency Preference */}
      <Card
        title="Default Ledger Currency"
        subtitle="Choose the primary denomination for amounts and balance reporting"
      >
        <div className="space-y-4 font-sans text-xs">
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            {(Object.keys(currencies) as CurrencyCode[]).map((code) => {
              const cfg = currencies[code];
              const isSelected = currency === code;
              return (
                <div
                  key={code}
                  onClick={() => setCurrency(code)}
                  className={`p-4 rounded border cursor-pointer transition-colors flex items-center justify-between ${
                    isSelected
                      ? 'bg-[rgba(194,164,104,0.12)] border-[#C2A468] text-[#ECE4D3]'
                      : 'bg-[#14120E] border-[rgba(236,228,211,0.08)] text-[rgba(236,228,211,0.7)] hover:border-[rgba(236,228,211,0.2)]'
                  }`}
                >
                  <div className="flex items-center gap-3">
                    <span className="w-8 h-8 rounded bg-[#1B1813] border border-[rgba(236,228,211,0.12)] flex items-center justify-center font-serif text-base font-bold text-[#C2A468]">
                      {cfg.symbol}
                    </span>
                    <div>
                      <p className="font-medium text-[#ECE4D3] text-sm">{cfg.name}</p>
                      <p className="text-[11px] text-[rgba(236,228,211,0.4)] font-mono">
                        Symbol: {cfg.symbol} • Code: {cfg.code}
                      </p>
                    </div>
                  </div>

                  {isSelected && (
                    <span className="w-5 h-5 rounded-full bg-[#C2A468] text-[#15130F] flex items-center justify-center font-bold text-xs">
                      ✓
                    </span>
                  )}
                </div>
              );
            })}
          </div>
          <p className="text-[11px] text-[rgba(236,228,211,0.45)]">
            Selection applies instantly to all ledger entries, heroes, charts, and netting views.
          </p>
        </div>
      </Card>

      {/* User Profile */}
      <Card title="Ledger Profile" subtitle="Your credentials on this private shared instance">
        <form onSubmit={handleSaveProfile} className="space-y-4">
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
            <Input
              label="Display Name"
              value={name}
              onChange={(e: React.ChangeEvent<HTMLInputElement>) => setName(e.target.value)}
            />
            <Input
              label="Primary Email"
              type="email"
              value={email}
              onChange={(e: React.ChangeEvent<HTMLInputElement>) => setEmail(e.target.value)}
            />
          </div>

          <div className="flex items-center justify-between pt-2 border-t border-[rgba(236,228,211,0.08)]">
            {savedSuccess ? (
              <span className="text-xs text-[#7A9B7A] flex items-center gap-1">
                <Check className="w-3.5 h-3.5" /> Changes committed
              </span>
            ) : (
              <span className="text-xs text-[rgba(236,228,211,0.4)]">
                Mock mode active — changes stored in local memory
              </span>
            )}
            <Button type="submit" variant="primary" size="sm">
              Update Profile
            </Button>
          </div>
        </form>
      </Card>

      {/* Fixture State & Guidance */}
      <Card title="Testing & Guidance" subtitle="Manage sandbox data and onboarding walkthrough">
        <div className="space-y-4 text-xs font-sans">
          <p className="text-[rgba(236,228,211,0.7)] leading-relaxed">
            truetally is operating in an in-memory client mode with realistic fixtures demonstrating salary income, groceries/rent, unsettled loans to Arthur Vance, and repayments from Clara Beauchamp and Sophie Moreau.
          </p>

          <div className="flex flex-wrap items-center justify-between gap-3 pt-3 border-t border-[rgba(236,228,211,0.08)]">
            <div>
              <p className="font-medium text-[#ECE4D3]">Interactive App Walkthrough</p>
              <p className="text-[11px] text-[rgba(236,228,211,0.45)]">
                Review the core principles of interpersonal loan netting.
              </p>
            </div>
            <Button
              variant="secondary"
              size="sm"
              onClick={() => {
                localStorage.removeItem('truetally_onboarded');
                window.dispatchEvent(new CustomEvent('truetally_open_walkthrough'));
              }}
            >
              Launch Walkthrough
            </Button>
          </div>

          <div className="flex flex-wrap items-center justify-between gap-3 pt-3 border-t border-[rgba(236,228,211,0.08)]">
            <div>
              <p className="font-medium text-[#ECE4D3]">Reset Fixtures to Initial Seed</p>
              <p className="text-[11px] text-[rgba(236,228,211,0.45)]">
                Restores original transactions, categories, and loan links.
              </p>
            </div>
            <Button
              variant="secondary"
              size="sm"
              onClick={handleResetData}
            >
              <RotateCcw className="w-3.5 h-3.5 mr-1.5" />
              {resetSuccess ? 'Reset Complete' : 'Reset Fixtures'}
            </Button>
          </div>
        </div>
      </Card>

      {/* Solid Fill Sign Out Button */}
      <div className="pt-2">
        <button
          onClick={logout}
          className="bg-[#9C5B44] text-[#ECE4D3] hover:bg-[#B87258] active:bg-[#854B37] px-6 py-2.5 rounded font-sans text-xs font-semibold tracking-wide shadow-md transition-colors cursor-pointer"
        >
          Sign Out
        </button>
      </div>
    </div>
  );
};
