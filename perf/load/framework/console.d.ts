// @types/k6 does not declare the console that k6 provides, and the DOM lib would
// bring in browser globals that k6 lacks.
declare global {
  const console: {
    log(...data: unknown[]): void;
    info(...data: unknown[]): void;
    warn(...data: unknown[]): void;
    error(...data: unknown[]): void;
    debug(...data: unknown[]): void;
  };
}

export {};
