/** Surfaces that light up where the pointer is; they read --mx and --my in _motion.scss. */
const LIT = '.figure, .entry, .door-front';

/**
 * A soft shadow that trails the mouse, plus the pointer position for lit surfaces.
 * Does nothing on touch screens or when reduced motion is requested. Returns a cleanup function.
 */
export function startPointerInk(doc: Document): () => void {
  const view = doc.defaultView;
  const wants = view?.matchMedia?.('(hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference)');
  if (!view || !wants?.matches) return () => {};

  const ink = doc.body.appendChild(doc.createElement('div'));
  ink.className = 'pointer-ink';
  ink.setAttribute('aria-hidden', 'true');

  let x = 0, y = 0, inkX = 0, inkY = 0, frame = 0;
  // The loop eases toward the pointer and stops once it arrives, so an idle page costs nothing.
  const follow = (): void => {
    inkX += (x - inkX) * 0.18;
    inkY += (y - inkY) * 0.18;
    ink.style.transform = `translate(${inkX}px, ${inkY}px)`;
    frame = Math.abs(x - inkX) + Math.abs(y - inkY) > 0.5 ? view.requestAnimationFrame(follow) : 0;
  };

  const move = (event: PointerEvent): void => {
    x = event.clientX;
    y = event.clientY;
    ink.classList.add('is-on');
    frame ||= view.requestAnimationFrame(follow);

    const lit = (event.target as Element).closest?.<HTMLElement>(LIT);
    if (lit) {
      const box = lit.getBoundingClientRect();
      lit.style.setProperty('--mx', `${x - box.left}px`);
      lit.style.setProperty('--my', `${y - box.top}px`);
    }
  };
  const leave = (): void => ink.classList.remove('is-on');

  doc.addEventListener('pointermove', move, { passive: true });
  doc.documentElement.addEventListener('pointerleave', leave);

  return () => {
    doc.removeEventListener('pointermove', move);
    doc.documentElement.removeEventListener('pointerleave', leave);
    view.cancelAnimationFrame(frame);
    ink.remove();
  };
}
