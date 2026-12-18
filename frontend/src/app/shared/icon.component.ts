import { Component, input } from '@angular/core';

export type IconName = 'home' | 'estates' | 'customers' | 'balance' | 'access' | 'grid';
@Component({
  selector: 'app-icon', host: { class: 'inline-flex shrink-0' },
  template: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" class="h-full w-full">
    @switch (name()) {
      @case ('home') { <path d="m3 10 9-7 9 7v10H3zM9 20v-7h6v7" /> }
      @case ('estates') { <path d="M4 21V7h7V3h9v18M2 21h20M7 10h1m-1 4h1m-1 4h1m6-11h3m-3 4h3m-3 4h3m-3 4h3" /> }
      @case ('customers') { <circle cx="9" cy="7" r="3" /><path d="M3 21v-3a6 6 0 0 1 12 0v3zm14-17a3 3 0 0 1 0 6m2 4a5 5 0 0 1 3 4v3h-4" /> }
      @case ('balance') { <path d="M4 4h16v16H4zM7 8h10M7 12h4m-4 4h3m5-4h2m-2 4h2" /> }
      @case ('access') { <path d="m12 2 8 3v6c0 5-4 8-8 11-4-3-8-6-8-11V5zM8 12l3 3 5-6" /> }
      @case ('grid') { <rect x="3" y="3" width="6" height="6" rx="1" /><rect x="15" y="3" width="6" height="6" rx="1" /><rect x="3" y="15" width="6" height="6" rx="1" /><rect x="15" y="15" width="6" height="6" rx="1" /> }
    }
  </svg>`
})
export class IconComponent { readonly name = input<IconName>('grid'); }
