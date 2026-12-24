import Link from 'next/link';
import { ZoomableImage } from '@/components/ZoomableImage';
import { ShowcaseVideo } from '@/components/ShowcaseVideo';

export default function HomePage() {
  return (
    <main className="flex flex-1 flex-col items-center justify-center px-6 py-24 text-center">
      <div className="mb-4 inline-flex items-center rounded-full border px-3 py-1 text-xs font-medium opacity-80">
        com.lore.unity v0.2.0 · Unity 2022.3.22f1 · Win (.dll) · Linux (.so) · macOS ARM64 (.dylib)
      </div>
      <h1 className="mb-4 text-4xl font-bold tracking-tight sm:text-5xl">
        Lore VCS for Unity &amp; VRChat
      </h1>
      <p className="mb-8 max-w-2xl text-lg text-fd-muted-foreground">
        Native P/Invoke FFI integration with Epic Games&apos; Lore version control — featuring an
        visual multi-branch commit graph, side-by-side intraline diff, live reload assist,
        WIP shelves, asset history, and one-click branch switching with VRChat avatar reload.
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
        <Link
          href="/docs/repository-setup"
          className="rounded-md border px-5 py-2.5 text-sm font-medium hover:bg-fd-accent"
        >
          Init Repo &amp; Remotes
        </Link>
      </div>
      <div className="mt-14 w-full max-w-5xl overflow-hidden rounded-xl border shadow-lg text-left">
        <div className="border-b bg-fd-card px-4 py-2 text-xs font-medium text-fd-muted-foreground">
          Lore VCS Multi-Branch Commit Graph &amp; Side-by-Side Diff · Felix Feline Avatar · Unity 2022.3.22f1
        </div>
        <div className="px-2 pb-2">
          <ZoomableImage
            src={`${process.env.NEXT_PUBLIC_BASE_PATH || ''}/screenshots/history-commit-inspector.png`}
            alt="Lore VCS multi-branch commit graph and side-by-side diff for the Felix Feline avatar inside Unity 2022.3.22f1"
          />
        </div>
      </div>
      <div className="mt-10 w-full max-w-5xl text-left">
        <ShowcaseVideo title="Live Unity 2022.3.22f1 Showcase — Felix Feline Texture Diff, Commit Graph &amp; Avatar Reload" />
      </div>
      <div className="mt-8 grid w-full max-w-5xl grid-cols-1 gap-6 text-left sm:grid-cols-2">
        <div className="group overflow-hidden rounded-xl border bg-fd-card shadow-sm transition hover:border-fd-primary">
          <div className="border-b px-2">
            <ZoomableImage
              src={`${process.env.NEXT_PUBLIC_BASE_PATH || ''}/screenshots/felix-texture-diff-editor.png`}
              alt="Felix Feline VRChat avatar in Unity Scene View alongside docked Lore VCS Before/After texture diff"
            />
          </div>
          <Link href="/docs/visual-history" className="block px-4 py-3 text-sm font-medium group-hover:text-fd-primary">
            Felix Feline in Unity + Live Texture Diff →
          </Link>
        </div>
        <div className="group overflow-hidden rounded-xl border bg-fd-card shadow-sm transition hover:border-fd-primary">
          <div className="border-b px-2">
            <ZoomableImage
              src={`${process.env.NEXT_PUBLIC_BASE_PATH || ''}/screenshots/texture-diff-coat-swipe.png`}
              alt="Lore VCS Swipe comparison showing warm orange fur Before vs brighter glacial coat After"
            />
          </div>
          <Link href="/docs/visual-history" className="block px-4 py-3 text-sm font-medium group-hover:text-fd-primary">
            Swipe &amp; Pixel Diff for Fur Repaints →
          </Link>
        </div>
        <div className="group overflow-hidden rounded-xl border bg-fd-card shadow-sm transition hover:border-fd-primary">
          <div className="border-b px-2">
            <ZoomableImage
              src={`${process.env.NEXT_PUBLIC_BASE_PATH || ''}/screenshots/felix-avatar-workspace.png`}
              alt="Felix Feline multi-branch workspace inside Unity 2022.3.22f1 with Lore VCS commit graph and Swipe preview"
            />
          </div>
          <Link href="/docs/artist-workflows" className="block px-4 py-3 text-sm font-medium group-hover:text-fd-primary">
            Multi-Branch Avatar Workspace &amp; One-Click Reload →
          </Link>
        </div>
        <div className="group overflow-hidden rounded-xl border bg-fd-card shadow-sm transition hover:border-fd-primary">
          <div className="border-b px-2">
            <ZoomableImage
              src={`${process.env.NEXT_PUBLIC_BASE_PATH || ''}/screenshots/branches-tab.png`}
              alt="One-click branch switching for glacial-look, main, and crimson-comfy inside Unity 2022.3.22f1"
            />
          </div>
          <Link href="/docs/artist-workflows" className="block px-4 py-3 text-sm font-medium group-hover:text-fd-primary">
            Switch Looks Safely with WIP Shelves →
          </Link>
        </div>
      </div>
    </main>
  );
}
