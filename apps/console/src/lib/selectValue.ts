export function pickOption<T extends string | number>(
  current: T,
  options: readonly T[],
  preferred?: T,
): T {
  if (options.length === 0) return current;
  if (options.includes(current)) return current;
  if (preferred !== undefined && options.includes(preferred)) return preferred;
  return options[0];
}
