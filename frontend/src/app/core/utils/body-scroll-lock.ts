/**
 * Ref-counted document.body scroll lock shared by overlay modals and drawers.
 */
export class BodyScrollLock {
  private locked = false;

  setLocked(lock: boolean): void {
    if (typeof document === 'undefined' || this.locked === lock) {
      return;
    }
    this.locked = lock;
    const current = Number(document.body.dataset['scrollLockCount'] || '0');
    const next = Math.max(0, current + (lock ? 1 : -1));
    document.body.dataset['scrollLockCount'] = String(next);
    document.body.style.overflow = next > 0 ? 'hidden' : '';
  }
}
