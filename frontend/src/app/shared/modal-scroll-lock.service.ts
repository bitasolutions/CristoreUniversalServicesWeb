import { DOCUMENT } from '@angular/common';
import { inject, Injectable } from '@angular/core';

// Adapted from the salon service: nested dialogs each retain their own lock.
@Injectable({ providedIn: 'root' })
export class ModalScrollLockService {
  private readonly document = inject(DOCUMENT);
  private readonly owners = new Set<object>();
  setLocked(owner: object, locked: boolean): void {
    if (locked) this.owners.add(owner); else this.owners.delete(owner);
    for (const element of [this.document.documentElement, this.document.body])
      element.classList.toggle('modal-scroll-lock', this.owners.size > 0);
  }
}
