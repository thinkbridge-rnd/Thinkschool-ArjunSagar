import { ChangeDetectionStrategy, Component } from '@angular/core';
import { QuoteExplorer } from './quotes/quote-explorer';

@Component({
  selector: 'app-root',
  imports: [QuoteExplorer],
  templateUrl: './app.html',
  styleUrl: './app.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {}
