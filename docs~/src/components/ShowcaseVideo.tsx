export function ShowcaseVideo({ title = 'Lore VCS in Unity 2022.3.22f1 (1440p) — Edit, Commit, Diff, Rollback & Reload' }: { title?: string }) {
  const base = process.env.NEXT_PUBLIC_BASE_PATH || '';
  return (
    <figure className="my-6 overflow-hidden rounded-xl border bg-fd-card shadow-lg">
      <div className="border-b px-4 py-2 text-xs font-medium text-fd-muted-foreground">
        {title}
      </div>
      <video
        controls
        playsInline
        preload="metadata"
        poster={`${base}/screenshots/felix-texture-diff-editor.png`}
        className="block aspect-video w-full bg-black"
      >
        <source src={`${base}/videos/lore-unity-showcase.mp4`} type="video/mp4" />
        Your browser does not support embedded MP4 playback.
      </video>
    </figure>
  );
}
