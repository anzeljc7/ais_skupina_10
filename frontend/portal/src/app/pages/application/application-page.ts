import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { coverage, vehicleName } from '../../core/application';
import { Downloads } from '../../core/downloads';
import { FORMAT_PIPES } from '../../core/format';
import { KIND, VIEW } from '../../core/labels';
import { AppDocument } from '../../core/models';
import { ApplicationStore } from '../../core/store/application.store';
import { Icon } from '../../shared/icons';
import { More, Plate, StatusPill } from '../../shared/ui';
import { OfferCard, ProcessingCard, ProgressSteps, SupplementCard } from './parts';

/** One application: vehicle, 4-step progress, one main card by state, documents and history below. */
@Component({
  selector: 'app-application-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon, More, Plate, StatusPill, FORMAT_PIPES, ProgressSteps, ProcessingCard, SupplementCard, OfferCard],
  templateUrl: './application-page.html',
})
export class ApplicationPage {
  /** Route parameter :id and query parameter ?oddana=1 (right after the submission). */
  readonly id = input.required<string>();
  readonly oddana = input<string>();

  protected readonly store = inject(ApplicationStore);
  protected readonly downloads = inject(Downloads);

  protected readonly app = computed(() => this.store.application(this.id()));
  protected readonly name = computed(() => (this.app() ? vehicleName(this.app()!) : ''));
  protected readonly cover = computed(() => (this.app() ? coverage(this.app()!) : ''));
  protected readonly documents = computed(() => [...(this.app()?.documents ?? [])].sort((x, y) => x.round - y.round));
  protected readonly history = computed(() => [...(this.app()?.history ?? [])].reverse());
  protected readonly justSubmitted = computed(
    () => !!this.oddana() && (this.app()?.status === 'ODDANA' || this.app()?.status === 'V_OBRAVNAVI'),
  );

  protected docLabel(d: AppDocument): string {
    return KIND[d.kind] + (d.view ? ' · ' + VIEW[d.view] : '');
  }
}
