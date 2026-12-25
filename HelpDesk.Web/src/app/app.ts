import { DOCUMENT } from '@angular/common';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { startPointerInk } from './core/effects/pointer-ink';

@Component({
  imports: [RouterOutlet],
  selector: 'app-root',
  styleUrl: './app.scss',
  templateUrl: './app.html',
})
export class App {
  protected readonly title = signal('HelpDesk.Web');

  constructor() {
    const stop = startPointerInk(inject(DOCUMENT));
    inject(DestroyRef).onDestroy(stop);
  }
}
