import { Component, inject } from '@angular/core';
import { DialogComponent } from './dialog.component';
import { DialogService } from './dialog.service';

@Component({
  selector: 'app-dialog-host', imports: [DialogComponent],
  template: `
    <app-dialog [open]="dialogs.confirmation() !== null" [title]="dialogs.confirmation()?.title ?? 'Confirm action'"
      kind="alertdialog" [description]="dialogs.confirmation()?.message ?? ''" (dismissed)="dialogs.respond(false)">
      <div dialog-actions>
        <button type="button" class="secondary" data-dialog-initial-focus (click)="dialogs.respond(false)">{{ dialogs.confirmation()?.cancelLabel ?? 'No' }}</button>
        <button type="button" class="confirm-button" (click)="dialogs.respond(true)">{{ dialogs.confirmation()?.confirmLabel ?? 'Yes' }}</button>
      </div>
    </app-dialog>
    <app-dialog [open]="dialogs.message() !== null" [title]="dialogs.message()?.title ?? 'Message'" (dismissed)="dialogs.message.set(null)">
      <p class="whitespace-pre-wrap break-words text-sm text-slate-600">{{ dialogs.message()?.message }}</p>
      <div dialog-actions><button type="button" class="primary" data-dialog-initial-focus (click)="dialogs.message.set(null)">Close</button></div>
    </app-dialog>
  `
})
export class DialogHostComponent { readonly dialogs = inject(DialogService); }
