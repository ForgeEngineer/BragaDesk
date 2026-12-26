/** What lies over the page, the front one last: Escape is for that one only. */
export const layers: object[] = [];

export const isFront = (layer: object): boolean => layers.at(-1) === layer;

/** Call it before something opens in front, and what it returns when that is gone: the keyboard goes on where it was. */
export function keepFocus(): () => void {
  const before = document.activeElement;
  return () => {
    setTimeout(() => {
      if (before instanceof HTMLElement && before.isConnected && document.activeElement === document.body) before.focus({ preventScroll: true });
    });
  };
}

export function removeLayer(layer: object): void {
  const at = layers.indexOf(layer);
  if (at >= 0) layers.splice(at, 1);
}
