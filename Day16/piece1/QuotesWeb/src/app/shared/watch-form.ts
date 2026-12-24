import { DestroyRef } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormGroup } from '@angular/forms';
import { merge } from 'rxjs';

/**
 * Calls `onChange` for every event of the group AND of each of its controls. The group alone is not enough: a child's
 * touched/pristine change is re-emitted by the group only when the GROUP's own flag flips, so once one field has been
 * touched, touching the second one produces no group event and a signal-driven view would never learn of it.
 */
export function watchForm(group: FormGroup, onChange: () => void, destroyRef: DestroyRef): void {
  merge(group.events, ...Object.values(group.controls).map((control) => control.events))
    .pipe(takeUntilDestroyed(destroyRef))
    .subscribe(onChange);
}
