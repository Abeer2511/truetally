import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useAuth } from '../hooks/useAuth';
import { Input } from '../components/ui/Input';
import { Button } from '../components/ui/Button';
import { KeyRound, ArrowRight } from 'lucide-react';

export const LoginPage: React.FC = () => {
  const navigate = useNavigate();
  const { login } = useAuth();

  const [isSignUp, setIsSignUp] = useState(false);
  const [email, setEmail] = useState('julian@thorne.capital');
  const [password, setPassword] = useState('••••••••••••');
  const [name, setName] = useState('Julian Thorne');

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (isSignUp) {
      localStorage.removeItem('truetally_onboarded');
    }
    login(email || 'julian@thorne.capital', isSignUp ? name : undefined);
    navigate('/dashboard');
  };

  const handleQuickDemo = () => {
    login('julian@thorne.capital', 'Julian Thorne');
    navigate('/dashboard');
  };

  return (
    <div className="min-h-screen w-screen bg-[#15130F] flex flex-col justify-center items-center px-4 sm:px-6 relative overflow-hidden">
      {/* Discreet background branding watermark */}
      <div className="absolute font-serif text-[260px] font-bold text-[rgba(236,228,211,0.015)] pointer-events-none select-none">
        TT
      </div>

      <div className="w-full max-w-md relative z-10">
        {/* Header Monogram & Brand */}
        <div className="text-center mb-8">
          <div className="inline-flex items-center justify-center w-12 h-12 rounded-full border border-[rgba(194,164,104,0.3)] bg-[rgba(194,164,104,0.06)] text-[#C2A468] font-serif text-lg font-bold mb-4">
            TT
          </div>
          <h1 className="font-serif text-3xl font-normal text-[#ECE4D3] tracking-tight">
            truetally
          </h1>
          <p className="text-xs text-[rgba(236,228,211,0.5)] mt-1.5 font-sans tracking-wide">
            Private Ledger & Interpersonal Cashflow Netting
          </p>
        </div>

        {/* Portal Form Card */}
        <div className="bg-[#181612] border border-[rgba(236,228,211,0.1)] rounded p-7 sm:p-8 shadow-2xl space-y-6">
          <div className="flex items-center justify-between border-b border-[rgba(236,228,211,0.08)] pb-3">
            <h2 className="font-serif text-base font-normal text-[#ECE4D3]">
              {isSignUp ? 'New Client Onboarding' : 'Private Access Portal'}
            </h2>
            <span className="text-[10px] uppercase tracking-widest text-[#C2A468] font-mono">
              v1.0 Mock Mode
            </span>
          </div>

          <form onSubmit={handleSubmit} className="space-y-4">
            {isSignUp && (
              <Input
                label="Full Name"
                value={name}
                onChange={(e: React.ChangeEvent<HTMLInputElement>) => setName(e.target.value)}
                placeholder="e.g. Julian Thorne"
                required
              />
            )}

            <Input
              label="Account Email"
              type="email"
              value={email}
              onChange={(e: React.ChangeEvent<HTMLInputElement>) => setEmail(e.target.value)}
              placeholder="e.g. julian@thorne.capital"
              required
            />

            <Input
              label="Passkey / Secret"
              type="password"
              value={password}
              onChange={(e: React.ChangeEvent<HTMLInputElement>) => setPassword(e.target.value)}
              placeholder="Enter any secret key"
              required
            />

            <div className="pt-2">
              <Button type="submit" variant="primary" fullWidth size="md">
                <span>{isSignUp ? 'Create Private Profile' : 'Authenticate & Enter'}</span>
                <ArrowRight className="w-4 h-4 ml-1.5" />
              </Button>
            </div>
          </form>

          {/* Quick Demo Access */}
          <div className="pt-4 border-t border-[rgba(236,228,211,0.08)] text-center space-y-3">
            <Button
              type="button"
              variant="secondary"
              fullWidth
              size="sm"
              onClick={handleQuickDemo}
              className="text-xs"
            >
              <KeyRound className="w-3.5 h-3.5 mr-1.5 text-[#C2A468]" />
              Quick Enter as Julian Thorne (Demo)
            </Button>

            <button
              type="button"
              onClick={() => setIsSignUp(!isSignUp)}
              className="text-xs text-[rgba(236,228,211,0.5)] hover:text-[#ECE4D3] transition-colors"
            >
              {isSignUp
                ? 'Already registered? Return to sign in.'
                : 'Need a new shared profile? Create one.'}
            </button>
          </div>
        </div>

        {/* Discreet footer note */}
        <p className="text-[11px] text-center text-[rgba(236,228,211,0.35)] mt-6 font-sans">
          Fiduciary privacy mode active • Interpersonal transfers excluded from net calculations
        </p>
      </div>
    </div>
  );
};
