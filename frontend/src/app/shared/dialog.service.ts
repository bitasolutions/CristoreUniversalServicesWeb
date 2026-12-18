import { Injectable, signal } from '@angular/core';

export interface MessageDialog { title: string; message: string }
export interface ConfirmationDialog extends MessageDialog { confirmLabel: string; cancelLabel: string }

@Injectable({ providedIn: 'root' })
export class DialogService {
  readonly message = signal<MessageDialog | null>(null);
  readonly confirmation = signal<ConfirmationDialog | null>(null);
  private answer: ((accepted: boolean) => void) | null = null;

  showMessage(title: string, message: string): void { this.message.set({ title, message }); }
  confirm(title: string, message: string, confirmLabel = 'Yes', cancelLabel = 'No'): Promise<boolean> {
    // Never replace a pending consequential question with another operation.
    if (this.answer) return Promise.resolve(false);
    this.confirmation.set({ title, message, confirmLabel, cancelLabel });
    return new Promise(resolve => { this.answer = resolve; });
  }
  respond(accepted: boolean): void {
    const answer = this.answer; this.answer = null; this.confirmation.set(null); answer?.(accepted);
  }
  reset(): void { this.message.set(null); this.respond(false); }
}
