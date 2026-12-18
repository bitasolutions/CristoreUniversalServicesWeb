import { afterRenderEffect, Component, ElementRef, inject, input, OnDestroy, output, viewChild } from '@angular/core';
import { ModalScrollLockService } from './modal-scroll-lock.service';

let nextDialogId = 0;

@Component({
  selector: 'app-dialog',
  template: `
    <dialog #dialog class="app-dialog" [class.app-dialog-wide]="wide()" closedby="closerequest" [attr.aria-labelledby]="titleId" [attr.aria-describedby]="description() ? descriptionId : bodyId"
      [attr.role]="kind()" aria-modal="true" (cancel)="cancel($event)">
      <div class="dialog-layout">
        <header class="dialog-header">
          <span class="dialog-symbol" aria-hidden="true">{{ kind() === 'alertdialog' ? '?' : 'i' }}</span>
          <div class="min-w-0"><h2 [id]="titleId">{{ title() }}</h2>
            @if (description()) { <p [id]="descriptionId">{{ description() }}</p> }
          </div>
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
  readonly kind = input<'dialog' | 'alertdialog'>('dialog');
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
  private close(): void {
    this.element()?.nativeElement.close(); this.locks.setLocked(this, false);
    if (this.previousFocus?.isConnected) this.previousFocus.focus();
    this.previousFocus = null;
  }
  ngOnDestroy(): void { this.close(); }
}
