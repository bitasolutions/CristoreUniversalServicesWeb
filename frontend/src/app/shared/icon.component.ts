import { Component, input } from '@angular/core';

export type IconName = 'home' | 'dashboard' | 'estates' | 'customers' | 'balance' | 'access' | 'grid' | 'settings' | 'edit' | 'view' | 'opening' | 'charges' | 'messages' | 'mpesa' | 'delete' | 'download' | 'users' | 'key' | 'supplier' | 'chevron' | 'bank' | 'help';
@Component({
  selector: 'app-icon', host: { class: 'inline-flex shrink-0' },
  template: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" class="h-full w-full">
    @switch (name()) {
      @case ('dashboard') { <path d="M4 20V10m6 10V4m6 16v-7m4 7H2" /> }
      @case ('home') { <path d="m3 10 9-7 9 7v10H3zM9 20v-7h6v7" /> }
      @case ('estates') { <path d="M4 21V7h7V3h9v18M2 21h20M7 10h1m-1 4h1m-1 4h1m6-11h3m-3 4h3m-3 4h3m-3 4h3" /> }
      @case ('customers') { <circle cx="9" cy="7" r="3" /><path d="M3 21v-3a6 6 0 0 1 12 0v3zm14-17a3 3 0 0 1 0 6m2 4a5 5 0 0 1 3 4v3h-4" /> }
      @case ('balance') { <path d="M4 4h16v16H4zM7 8h10M7 12h4m-4 4h3m5-4h2m-2 4h2" /> }
      @case ('access') { <path d="m12 2 8 3v6c0 5-4 8-8 11-4-3-8-6-8-11V5zM8 12l3 3 5-6" /> }
      @case ('grid') { <rect x="3" y="3" width="6" height="6" rx="1" /><rect x="15" y="3" width="6" height="6" rx="1" /><rect x="3" y="15" width="6" height="6" rx="1" /><rect x="15" y="15" width="6" height="6" rx="1" /> }
      @case ('edit') { <path d="M4 20h4L19 9a2.8 2.8 0 0 0-4-4L4 16zm9.5-13.5 4 4" /> }
      @case ('help') { <circle cx="12" cy="12" r="9" /><path d="M9.5 9a2.5 2.5 0 1 1 3.5 2.3c-.6.3-1 .8-1 1.5V14M12 17h.01" /> }
      @case ('view') { <path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12z" /><circle cx="12" cy="12" r="3" /> }
      @case ('opening') { <path d="M4 4h12l4 4v12H4zM8 10h8m-8 4h5" /><path d="M16 4v4h4" /> }
      @case ('messages') { <path d="M4 5h16v11H9l-5 4zM8 9h8m-8 3h5" /> }
      @case ('mpesa') { <rect x="6" y="2" width="12" height="20" rx="2" /><path d="M10 18h4M9 7h6m-6 4h6" /> }
      @case ('delete') { <path d="M4 7h16M9 7V4h6v3m-8 0 1 13h8l1-13M10 11v6m4-6v6" /> }
      @case ('download') { <path d="M12 4v11m-5-5 5 5 5-5M5 20h14" /> }
      @case ('users') { <circle cx="9" cy="8" r="3.5" /><path d="M2.5 20a6.5 6.5 0 0 1 13 0M16 11.5l2 2 4-4" /> }
      @case ('supplier') { <path d="M2 6h11v10H2zM13 9h4l4 4v3h-8M6 19a2 2 0 1 0 0-4 2 2 0 0 0 0 4zm11 0a2 2 0 1 0 0-4 2 2 0 0 0 0 4z" /> }
      @case ('bank') { <path d="M3 9 12 4l9 5M4 9h16M5 9v9m4.5-9v9m5-9v9M19 9v9M3 20h18" /> }
      @case ('chevron') { <path d="m6 9 6 6 6-6" /> }
      @case ('key') { <circle cx="8" cy="15" r="4" /><path d="m11 12 9-9m-4 4 3 3m-5-1 2 2" /> }
      @case ('charges') { <circle cx="12" cy="12" r="9" /><path d="M15 9.5c-.5-1-1.6-1.5-3-1.5-1.7 0-3 .8-3 2s1.3 1.7 3 2 3 .8 3 2-1.3 2-3 2c-1.4 0-2.5-.5-3-1.5M12 6v2m0 8v2" /> }
      @case ('settings') { <circle cx="12" cy="12" r="3" /><path d="M19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z" /> }
    }
  </svg>`
})
export class IconComponent { readonly name = input<IconName>('grid'); }
