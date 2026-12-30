import { ComponentFixture, TestBed } from '@angular/core/testing';

import { BpConfirmDialogComponent } from './bp-confirm-dialog.component';

describe('BpConfirmDialogComponent', () => {
  let fixture: ComponentFixture<BpConfirmDialogComponent>;

  beforeEach(() => {
    fixture = TestBed.createComponent(BpConfirmDialogComponent);
    fixture.componentRef.setInput('heading', 'Cerrar mesa');
    fixture.componentRef.setInput('message', 'No se puede deshacer.');
    fixture.componentRef.setInput('confirmLabel', 'Confirmar');
    fixture.detectChanges();
  });

  function button(text: string): HTMLButtonElement {
    const buttons = [...fixture.nativeElement.querySelectorAll('button')] as HTMLButtonElement[];
    return buttons.find((candidate) => candidate.textContent?.trim() === text)!;
  }

  it('cannot be confirmed twice while the action runs, but can be closed', () => {
    fixture.componentRef.setInput('busy', true);
    fixture.detectChanges();

    expect(button('Confirmar').disabled).toBe(true);
    expect(button('Cancelar').disabled).toBe(false);
  });

  it('is cancelled with Escape', () => {
    const cancelled = jest.fn();
    fixture.componentInstance.cancelled.subscribe(cancelled);
    fixture.nativeElement
      .querySelector('[role="alertdialog"]')
      .dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));

    expect(cancelled).toHaveBeenCalledTimes(1);
  });
});
