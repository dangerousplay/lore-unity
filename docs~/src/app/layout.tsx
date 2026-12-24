import './global.css';
import { RootProvider } from 'fumadocs-ui/provider';
import type { ReactNode } from 'react';

export const metadata = {
  title: 'Lore VCS for Unity & VRChat',
  description: 'Artist-friendly, AI-agent/MCP-ready Lore version control integration for Unity 2022.3.22f1 on Windows and Linux.',
};

export default function Layout({ children }: { children: ReactNode }) {
  return (
    <html lang="en" suppressHydrationWarning>
      <body className="flex flex-col min-h-screen">
        <RootProvider>{children}</RootProvider>
      </body>
    </html>
  );
}
