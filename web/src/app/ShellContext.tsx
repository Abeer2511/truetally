import { createContext, useContext, type ReactNode } from "react";

const ShellContext = createContext(false);

export function ShellProvider({ children }: { children: ReactNode }) {
  return <ShellContext.Provider value={true}>{children}</ShellContext.Provider>;
}

export function useInsideShell(): boolean {
  return useContext(ShellContext);
}
