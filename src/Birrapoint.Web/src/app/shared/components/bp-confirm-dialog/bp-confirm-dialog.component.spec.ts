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

  it('is named by its heading, or by a name of its own', () => {
    const dialog = fixture.nativeElement.querySelector('[role="alertdialog"]') as HTMLElement;
    expect(dialog.getAttribute('aria-labelledby')).toBe('bp-confirm-title');

    fixture.componentRef.setInput('name', 'Confirmar cierre');
    fixture.detectChanges();

    expect(dialog.getAttribute('aria-label')).toBe('Confirmar cierre');
    expect(dialog.hasAttribute('aria-labelledby')).toBe(false);
    expect(dialog.querySelector('h2')?.textContent).toBe('Cerrar mesa');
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
