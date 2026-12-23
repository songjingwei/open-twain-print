/** Bounded internal HTTP for watcher probes and ticket exchange only. */
export const INTERNAL_HTTP_TIMEOUT_MS = 8_000;

/** Runs async work (including JSON parse) under a combined external + deadline abort. */
export async function withDeadline<T>(
  run: (signal: AbortSignal) => Promise<T>,
  timeoutMs: number,
  externalSignal?: AbortSignal,
): Promise<T> {
  const controller = new AbortController();
  let externalHandler: (() => void) | undefined;

  const abortPromise = new Promise<never>((_, reject) => {
    const fail = () => {
      reject(
        controller.signal.reason ??
          new DOMException("The operation was aborted", "AbortError"),
      );
    };
    if (controller.signal.aborted) {
      fail();
    } else {
      controller.signal.addEventListener("abort", fail, { once: true });
    }
  });

  const timer = setTimeout(() => {
    controller.abort();
  }, timeoutMs);

  if (externalSignal) {
    externalHandler = () => {
      if (!controller.signal.aborted) {
        controller.abort(externalSignal.reason);
      }
    };
    if (externalSignal.aborted) {
      externalHandler();
    } else {
      externalSignal.addEventListener("abort", externalHandler, { once: true });
    }
  }

  if (controller.signal.aborted) {
    clearTimeout(timer);
    if (externalSignal && externalHandler) {
      externalSignal.removeEventListener("abort", externalHandler);
    }
    return abortPromise;
  }

  let work: Promise<T>;
  try {
    work = run(controller.signal);
  } catch (error) {
    clearTimeout(timer);
    if (externalSignal && externalHandler) {
      externalSignal.removeEventListener("abort", externalHandler);
    }
    throw error;
  }

  try {
    return await Promise.race([work, abortPromise]);
  } finally {
    clearTimeout(timer);
    if (externalSignal && externalHandler) {
      externalSignal.removeEventListener("abort", externalHandler);
    }
  }
}
