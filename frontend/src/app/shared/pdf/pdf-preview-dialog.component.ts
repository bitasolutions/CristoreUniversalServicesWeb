import { Component, computed, effect, ElementRef, inject, input, OnDestroy, output, signal, untracked, viewChild } from '@angular/core';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { DialogComponent } from '../dialog.component';
import { RenderedPdf } from './pdf-renderer.service';

/** Shared PDF preview (M12): shows a rendered PDF with Download and Print. The object URL is revoked when it closes. */
@Component({
  selector: 'app-pdf-preview-dialog', imports: [DialogComponent],
  template: `
    <app-dialog [open]="!!pdf()" [wide]="true" [title]="title()" [description]="pdf()?.fileName ?? ''" (dismissed)="closed.emit()">
      @if (safeUrl(); as url) {
        <iframe #frame class="h-[65vh] w-full rounded-md border border-slate-200 bg-slate-100" [src]="url" [title]="title()"></iframe>
      }
      <div dialog-actions>
        <button type="button" class="primary" (click)="download()" data-dialog-initial-focus>Download PDF</button>
        <button type="button" (click)="print()">Print</button>
        <button type="button" class="cancel-button" (click)="closed.emit()">Close</button>
      </div>
    </app-dialog>`
})
export class PdfPreviewDialogComponent implements OnDestroy {
  private readonly sanitizer = inject(DomSanitizer);
  readonly pdf = input<RenderedPdf | null>(null);
  readonly title = input('Preview');
  readonly closed = output<void>();
  private readonly frame = viewChild<ElementRef<HTMLIFrameElement>>('frame');
  private readonly url = signal<string | null>(null);
  readonly safeUrl = computed<SafeResourceUrl | null>(() => {
    const url = this.url();
    return url ? this.sanitizer.bypassSecurityTrustResourceUrl(url) : null;
  });

  constructor() {
    effect(() => {
      const pdf = this.pdf();
      untracked(() => this.revoke());
      this.url.set(pdf ? URL.createObjectURL(pdf.blob) : null);
    });
  }

  download(): void {
    const pdf = this.pdf(); const url = this.url();
    if (!pdf || !url) return;
    const a = document.createElement('a');
    a.href = url; a.download = pdf.fileName; a.click();
  }

  print(): void {
    const win = this.frame()?.nativeElement.contentWindow;
    if (win) { win.focus(); win.print(); }
  }

  ngOnDestroy(): void { this.revoke(); }

  private revoke(): void {
    const url = this.url();
    if (url) URL.revokeObjectURL(url);
  }
}
