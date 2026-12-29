// Appends the anchor to the DOM (some engines, notably Firefox, don't reliably fire a click on a
// detached element) and defers the revoke to a macrotask instead of doing it right after click()
// (some engines, including iOS Safari, can cancel a still-in-flight download if the object URL is
// revoked too eagerly). Chromium, the only E2E browser, tolerates both shortcuts.
export function downloadBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  anchor.style.display = 'none';
  document.body.appendChild(anchor);
  anchor.click();
  setTimeout(() => {
    document.body.removeChild(anchor);
    URL.revokeObjectURL(url);
  }, 0);
}
