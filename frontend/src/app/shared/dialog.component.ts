import { afterRenderEffect, Component, ElementRef, inject, input, OnDestroy, output, viewChild } from '@angular/core';
import { ModalScrollLockService } from './modal-scroll-lock.service';

let nextDialogId = 0;

@Component({
  selector: 'app-dialog',
  template: `
    <dialog #dialog class="app-dialog" [class.app-dialog-wide]="wide()" [class.app-dialog-xl]="extraWide()" closedby="closerequest" [attr.aria-labelledby]="titleId" [attr.aria-describedby]="description() ? descriptionId : bodyId"
      [attr.role]="kind()" aria-modal="true" (cancel)="cancel($event)">
      <div class="dialog-layout">
        <header class="dialog-header">
          <span class="dialog-symbol" aria-hidden="true">{{ kind() === 'alertdialog' ? '?' : 'i' }}</span>
          <div class="min-w-0"><h2 [id]="titleId">{{ title() }}</h2>
            @if (description()) { <p [id]="descriptionId">{{ description() }}</p> }
          </div>
          @if (closable()) {
            <button type="button" class="dialog-close" [disabled]="busy()" aria-label="Close" title="Close" (click)="requestClose()">
              <svg viewBox="0 0 24 24" class="h-5 w-5" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true"><path d="M6 6l12 12M18 6 6 18" /></svg>
            </button>
          }
        </header>
        <div class="dialog-body" [id]="bodyId"><ng-content /></div>
        <footer class="dialog-actions"><ng-content select="[dialog-actions]" /></footer>
      </div>
    </dialog>
  `
})
export class DialogComponent implements OnDestroy {
  readonly open = input(false);
  readonly title = input.required<string>();
  readonly description = input('');
  readonly busy = input(false);
  /** Wider layout for multi-column business forms; height and internal scrolling are unchanged. */
  readonly wide = input(false);
  /** Document-entry layout (invoices): nearly the full screen width. */
  readonly extraWide = input(false);
  readonly kind = input<'dialog' | 'alertdialog'>('dialog');
  /** Shows the top-right X. Off only where closing is not allowed (e.g. a required password change). */
  readonly closable = input(true);
  readonly dismissed = output<void>();
  readonly titleId = `dialog-title-${++nextDialogId}`;
  readonly descriptionId = `dialog-description-${nextDialogId}`;
  readonly bodyId = `dialog-body-${nextDialogId}`;
  private readonly element = viewChild<ElementRef<HTMLDialogElement>>('dialog');
  private readonly locks = inject(ModalScrollLockService);
  private previousFocus: HTMLElement | null = null;

  constructor() {
    afterRenderEffect(() => {
      const element = this.element()?.nativeElement;
      if (!element) return;
      if (this.open() && !element.open) {
        this.previousFocus = element.ownerDocument.activeElement as HTMLElement | null;
        element.showModal(); this.locks.setLocked(this, true);
        element.querySelector<HTMLElement>('[data-dialog-initial-focus]')?.focus();
      } else if (!this.open() && element.open) this.close();
    });
  }
  cancel(event: Event): void {
    event.preventDefault();
    if (!this.busy()) this.dismissed.emit();
  }
  /** The X does exactly what Escape does: asks the owner to close; never while a write is in progress. */
  requestClose(): void { if (!this.busy()) this.dismissed.emit(); }
  private close(): void {
    this.element()?.nativeElement.close(); this.locks.setLocked(this, false);
    if (this.previousFocus?.isConnected) this.previousFocus.focus();
    this.previousFocus = null;
  }
  ngOnDestroy(): void { this.close(); }
}
