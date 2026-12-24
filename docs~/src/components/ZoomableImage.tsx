'use client';

import { useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { RotateCcw, X, ZoomIn, ZoomOut } from 'lucide-react';

interface ZoomableImageProps {
  src?: string;
  alt?: string;
  className?: string;
}

export function ZoomableImage({ src, alt, className }: ZoomableImageProps) {
  const [open, setOpen] = useState(false);
  const [mounted, setMounted] = useState(false);
  const [scale, setScale] = useState(1);
  const [offset, setOffset] = useState({ x: 0, y: 0 });
  const dragRef = useRef<{ active: boolean; startX: number; startY: number; origX: number; origY: number }>({
    active: false,
    startX: 0,
    startY: 0,
    origX: 0,
    origY: 0,
  });

  useEffect(() => {
    setMounted(true);
  }, []);

  useEffect(() => {
    if (!open) return;
    const prevOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';

    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setOpen(false);
      } else if (e.key === '+' || e.key === '=') {
        setScale((s) => Math.min(3, Math.round((s + 0.25) * 100) / 100));
      } else if (e.key === '-') {
        setScale((s) => {
          const next = Math.max(1, Math.round((s - 0.25) * 100) / 100);
          if (next === 1) setOffset({ x: 0, y: 0 });
          return next;
        });
      } else if (e.key === '0') {
        setScale(1);
        setOffset({ x: 0, y: 0 });
      }
    };

    window.addEventListener('keydown', onKeyDown);
    return () => {
      document.body.style.overflow = prevOverflow;
      window.removeEventListener('keydown', onKeyDown);
    };
  }, [open]);

  if (!src) return null;

  const openModal = () => {
    setScale(1);
    setOffset({ x: 0, y: 0 });
    setOpen(true);
  };

  const adjustScale = (delta: number) => {
    setScale((prev) => {
      const next = Math.max(1, Math.min(3, Math.round((prev + delta) * 100) / 100));
      if (next === 1) setOffset({ x: 0, y: 0 });
      return next;
    });
  };

  const resetView = () => {
    setScale(1);
    setOffset({ x: 0, y: 0 });
  };

  const handleWheel = (e: React.WheelEvent<HTMLDivElement>) => {
    e.preventDefault();
    adjustScale(e.deltaY < 0 ? 0.25 : -0.25);
  };

  const handleDoubleClick = (e: React.MouseEvent<HTMLImageElement>) => {
    e.stopPropagation();
    if (scale > 1) {
      resetView();
    } else {
      setScale(2);
    }
  };

  const handlePointerDown = (e: React.PointerEvent<HTMLImageElement>) => {
    if (scale <= 1) return;
    e.stopPropagation();
    e.currentTarget.setPointerCapture(e.pointerId);
    dragRef.current = {
      active: true,
      startX: e.clientX,
      startY: e.clientY,
      origX: offset.x,
      origY: offset.y,
    };
  };

  const handlePointerMove = (e: React.PointerEvent<HTMLImageElement>) => {
    if (!dragRef.current.active) return;
    setOffset({
      x: dragRef.current.origX + (e.clientX - dragRef.current.startX),
      y: dragRef.current.origY + (e.clientY - dragRef.current.startY),
    });
  };

  const handlePointerUp = (e: React.PointerEvent<HTMLImageElement>) => {
    if (!dragRef.current.active) return;
    dragRef.current.active = false;
    try {
      e.currentTarget.releasePointerCapture(e.pointerId);
    } catch {
      // Ignore if pointer capture was already released.
    }
  };

  return (
    <>
      <span
        role="button"
        tabIndex={0}
        aria-label={alt ? `Zoom image: ${alt}` : 'Zoom image'}
        onClick={openModal}
        onKeyDown={(e) => {
          if (e.key === 'Enter' || e.key === ' ') {
            e.preventDefault();
            openModal();
          }
        }}
        className="group relative my-2 inline-block w-full cursor-zoom-in overflow-hidden rounded-lg align-top focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-fd-primary"
      >
        <img src={src} alt={alt ?? ''} className={`block w-full transition-transform duration-200 group-hover:scale-[1.005] ${className ?? ''}`} />
        <span className="pointer-events-none absolute bottom-2.5 right-2.5 inline-flex items-center gap-1.5 rounded-full border border-white/15 bg-black/75 px-2.5 py-1 text-xs font-medium text-white opacity-0 shadow-md backdrop-blur-sm transition-opacity duration-150 group-hover:opacity-100">
          <ZoomIn className="h-3.5 w-3.5" />
          Click to zoom
        </span>
      </span>

      {mounted && open
        ? createPortal(
            <div
              role="dialog"
              aria-modal="true"
              aria-label={alt || 'Expanded image preview'}
              onClick={() => setOpen(false)}
              className="fixed inset-0 z-50 flex flex-col bg-black/90 backdrop-blur-sm"
            >
              <div
                onClick={(e) => e.stopPropagation()}
                className="flex items-center justify-between gap-4 border-b border-white/10 bg-black/60 px-4 py-2.5 text-white"
              >
                <span className="truncate text-sm font-medium text-white/90">{alt || 'Image Preview'}</span>
                <div className="flex shrink-0 items-center gap-1.5">
                  <button
                    type="button"
                    onClick={() => adjustScale(-0.25)}
                    disabled={scale <= 1}
                    title="Zoom out (-)"
                    className="rounded-md border border-white/15 bg-white/10 p-1.5 text-white hover:bg-white/20 disabled:opacity-40"
                  >
                    <ZoomOut className="h-4 w-4" />
                  </button>
                  <span className="min-w-[3.25rem] text-center text-xs font-semibold tabular-nums text-white/90">
                    {Math.round(scale * 100)}%
                  </span>
                  <button
                    type="button"
                    onClick={() => adjustScale(0.25)}
                    disabled={scale >= 3}
                    title="Zoom in (+)"
                    className="rounded-md border border-white/15 bg-white/10 p-1.5 text-white hover:bg-white/20 disabled:opacity-40"
                  >
                    <ZoomIn className="h-4 w-4" />
                  </button>
                  <button
                    type="button"
                    onClick={resetView}
                    title="Reset zoom (0)"
                    className="ml-1 inline-flex items-center gap-1 rounded-md border border-white/15 bg-white/10 px-2.5 py-1.5 text-xs font-medium text-white hover:bg-white/20"
                  >
                    <RotateCcw className="h-3.5 w-3.5" />
                    Reset
                  </button>
                  <button
                    type="button"
                    onClick={() => setOpen(false)}
                    title="Close (Esc)"
                    aria-label="Close zoom preview"
                    className="ml-2 rounded-md border border-white/15 bg-white/10 p-1.5 text-white hover:bg-red-500/80"
                  >
                    <X className="h-4 w-4" />
                  </button>
                </div>
              </div>

              <div
                onWheel={handleWheel}
                className="flex flex-1 items-center justify-center overflow-hidden p-4 sm:p-8"
              >
                <img
                  src={src}
                  alt={alt ?? ''}
                  draggable={false}
                  onClick={(e) => e.stopPropagation()}
                  onDoubleClick={handleDoubleClick}
                  onPointerDown={handlePointerDown}
                  onPointerMove={handlePointerMove}
                  onPointerUp={handlePointerUp}
                  onPointerCancel={handlePointerUp}
                  style={{
                    transform: `translate3d(${offset.x}px, ${offset.y}px, 0) scale(${scale})`,
                    cursor: scale > 1 ? 'grab' : 'zoom-in',
                  }}
                  className="max-h-full max-w-full select-none rounded-md object-contain shadow-2xl transition-transform duration-75"
                />
              </div>
              <div className="border-t border-white/10 bg-black/50 px-4 py-1.5 text-center text-xs text-white/60">
                Scroll or use + / − to zoom · Double-click to toggle 200% · Drag to pan · Press Esc to close
              </div>
            </div>,
            document.body,
          )
        : null}
    </>
  );
}
