import Link from 'next/link';

export default function HomePage() {
  return (
    <main className="flex flex-1 flex-col items-center justify-center px-6 py-24 text-center">
      <div className="mb-4 inline-flex items-center rounded-full border px-3 py-1 text-xs font-medium opacity-80">
        com.lore.unity v0.2.0 · Unity 2022.3.22f1 · Windows &amp; Linux
      </div>
      <h1 className="mb-4 text-4xl font-bold tracking-tight sm:text-5xl">
        Lore VCS for Unity &amp; VRChat
      </h1>
      <p className="mb-8 max-w-2xl text-lg text-fd-muted-foreground">
        Native P/Invoke FFI integration with Epic Games&apos; Lore version control — built for VRChat
        3D artists and AI agents (MCP) with live reload assist, WIP shelves, commit inspection,
        asset history, and one-click branch switching with avatar reload.
      </p>
      <div className="flex flex-wrap items-center justify-center gap-4">
        <Link
          href="/docs"
          className="rounded-md bg-fd-primary px-5 py-2.5 text-sm font-medium text-fd-primary-foreground hover:opacity-90"
        >
          Read Documentation
        </Link>
        <Link
          href="/docs/installation"
          className="rounded-md border px-5 py-2.5 text-sm font-medium hover:bg-fd-accent"
        >
          Quick Start (Win &amp; Linux)
        </Link>
      </div>
      <div className="mt-14 w-full max-w-4xl overflow-hidden rounded-xl border shadow-lg">
        <img
          src={`${process.env.NEXT_PUBLIC_BASE_PATH || ''}/screenshots/changes-tab.png`}
          alt="Lore VCS Changes and Diff view running inside Unity 2022.3.22f1"
          className="w-full"
        />
      </div>
    </main>
  );
}
