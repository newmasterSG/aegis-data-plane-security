import { Dialog, DialogRef } from '@angular/cdk/dialog';
import { Overlay } from '@angular/cdk/overlay';
import { ComponentType } from '@angular/cdk/portal';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { ConfirmDialog, ConfirmOptions } from './confirm-dialog';

/**
 * Opens drawers (contextual details, e.g. a security event) and modals (focused actions that need
 * confirmation), per DESIGN.md §6. Both are CDK dialogs: focus is trapped, Escape closes, focus returns to the
 * trigger, and the panel has role="dialog" with aria-modal.
 */
@Injectable({ providedIn: 'root' })
export class Overlays {
  private readonly dialog = inject(Dialog);
  private readonly overlay = inject(Overlay);

  drawer<C, D, R = unknown>(component: ComponentType<C>, data: D, width = 560): DialogRef<R, C> {
    return this.dialog.open<R, D, C>(component, {
      data,
      width: `min(${width}px, 100vw)`,
      height: '100%',
      positionStrategy: this.overlay.position().global().right('0').top('0'),
      panelClass: 'aeg-drawer-panel',
      backdropClass: 'aeg-dialog-backdrop',
      autoFocus: 'dialog',
      restoreFocus: true,
    });
  }

  modal<C, D, R = unknown>(component: ComponentType<C>, data: D, width = 480): DialogRef<R, C> {
    return this.dialog.open<R, D, C>(component, {
      data,
      width: `min(${width}px, calc(100vw - 32px))`,
      maxHeight: 'calc(100vh - 64px)',
      panelClass: 'aeg-modal-panel',
      backdropClass: 'aeg-dialog-backdrop',
      autoFocus: 'first-tabbable',
      restoreFocus: true,
    });
  }

  /** Emits true only when the user explicitly confirms. */
  confirm(options: ConfirmOptions): Observable<boolean> {
    return this.modal<ConfirmDialog, ConfirmOptions, boolean>(
      ConfirmDialog,
      options,
      440,
    ).closed.pipe(map((result) => result === true));
  }
}
