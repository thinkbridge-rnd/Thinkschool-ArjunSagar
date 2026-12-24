/**
 * TEST-ONLY. jsdom (28) has no HTMLDialogElement.showModal/close. This shim toggles `open` and fires `close` the way a
 * browser does, so component logic (focus moves, close handling) can be unit-tested. It does NOT model the top layer or
 * the inert background: real modal behaviour is verified in Chrome (docs/day14-task1/03-verification-log.md).
 */
export function installDialogShim(): void {
  const proto = HTMLDialogElement.prototype as HTMLDialogElement & { __shim?: boolean };
  if (typeof proto.showModal === 'function' && !proto.__shim) return;
  proto.__shim = true;
  proto.showModal = function (this: HTMLDialogElement) {
    this.setAttribute('open', '');
  };
  proto.close = function (this: HTMLDialogElement) {
    if (!this.hasAttribute('open')) return;
    this.removeAttribute('open');
    this.dispatchEvent(new Event('close'));
  };
}
