import { Component, ElementRef, signal, viewChild } from '@angular/core';
import { IconComponent } from '../../shared/icon.component';
import { APP_VERSION } from '../../version';
import { GUIDE, GUIDE_INTRO, GUIDE_TITLE } from './user-guide';
import { userGuidePdf } from './user-guide-pdf';

/** Help › User guide: short steps per module, readable here and downloadable as a PDF (same text). Open to every signed-in user. */
@Component({
  selector: 'app-user-guide', imports: [IconComponent],
  host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-2 px-4 pt-4 pb-2">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="help" class="h-6 w-6 text-blue-700" />User guide</h1>
      <span class="text-sm text-slate-500">{{ intro }}</span>
      <button type="button" class="primary ml-auto" [disabled]="busy()" (click)="download()">
        <app-icon name="download" class="mr-1 h-4 w-4" />{{ busy() ? 'Preparing…' : 'Download PDF' }}</button>
    </header>
    <nav class="flex shrink-0 flex-wrap gap-1.5 px-4 pb-3" aria-label="Guide sections">
      @for (s of sections; track s.id) {
        <button type="button" class="secondary px-2.5 py-1 text-sm" (click)="go(s.id)">{{ s.title }}</button>
      }
    </nav>
    @if (error()) { <p class="field-error mx-4 mb-2" role="alert">{{ error() }}</p> }
    <section #content class="mx-4 mb-4 min-h-0 flex-1 overflow-y-auto rounded-md border border-slate-300 bg-white px-5 py-4" aria-label="Guide">
      <div class="grid gap-4 lg:grid-cols-2">
        @for (s of sections; track s.id; let n = $index) {
          <article [id]="'guide-' + s.id" class="rounded-md border border-slate-200 p-4">
            <h2 class="text-base font-semibold text-blue-800">{{ n + 1 }}. {{ s.title }}</h2>
            <p class="mb-2 text-xs text-slate-500">Where: {{ s.where }}</p>
            <ol class="list-decimal space-y-1 pl-5 text-sm text-slate-800">
              @for (step of s.steps; track $index) { <li>{{ step }}</li> }
            </ol>
            @if (s.tips?.length) {
              <ul class="mt-2 space-y-0.5 rounded bg-slate-50 px-3 py-2 text-xs text-slate-600">
                @for (tip of s.tips; track $index) { <li>Tip: {{ tip }}</li> }
              </ul>
            }
          </article>
        }
      </div>
    </section>
  `
})
export class UserGuideComponent {
  readonly sections = GUIDE;
  readonly intro = GUIDE_INTRO;
  readonly busy = signal(false);
  readonly error = signal('');
  private readonly content = viewChild.required<ElementRef<HTMLElement>>('content');

  /** Scrolls inside the guide panel only (no page scroll). */
  go(id: string): void {
    const box = this.content().nativeElement, target = box.querySelector<HTMLElement>('#guide-' + id);
    if (target) box.scrollTo({ top: target.offsetTop - box.offsetTop - 8, behavior: 'smooth' });
  }

  async download(): Promise<void> {
    this.busy.set(true); this.error.set('');
    try {
      const blob = await userGuidePdf(APP_VERSION);
      const url = URL.createObjectURL(blob), a = document.createElement('a');
      a.href = url; a.download = `${GUIDE_TITLE.replace(/[^A-Za-z0-9]+/g, '-').toLowerCase()}-v${APP_VERSION}.pdf`;
      document.body.appendChild(a); a.click(); a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 10_000);
    } catch { this.error.set('The PDF could not be prepared. Try again.'); }
    finally { this.busy.set(false); }
  }
}
