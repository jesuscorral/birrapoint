import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';

import { BpScoreSliderComponent } from './bp-score-slider.component';

@Component({
  imports: [ReactiveFormsModule, BpScoreSliderComponent],
  template: `
    <bp-score-slider
      id="aroma-score"
      label="Puntuación"
      [max]="max"
      [formControl]="control"
      [hasError]="true"
      errorMessage="Puntúa esta sección."
    />
  `,
})
class HostComponent {
  max = 12;
  control = new FormControl<number | null>(null, Validators.required);
}

describe('BpScoreSliderComponent', () => {
  let fixture: ComponentFixture<HostComponent>;
  let host: HostComponent;
  let bar: HTMLInputElement;

  beforeEach(() => {
    fixture = TestBed.createComponent(HostComponent);
    host = fixture.componentInstance;
    fixture.detectChanges();
    bar = fixture.nativeElement.querySelector('input[type="range"]');
  });

  function text(): string {
    return (fixture.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');
  }

  function pointer(type: string, button = 0): void {
    bar.dispatchEvent(new MouseEvent(type, { button }));
    fixture.detectChanges();
  }

  function press(key: string): void {
    bar.dispatchEvent(new KeyboardEvent('keydown', { key }));
    fixture.detectChanges();
  }

  it('says that it is not scored, on screen and to a screen reader', () => {
    expect(host.control.value).toBeNull();
    expect(text()).toContain('Sin puntuar');
    expect(bar.getAttribute('aria-valuetext')).toBe('Sin puntuar, máximo 12');
  });

  it('is labelled and shows its range', () => {
    const name = document.getElementById(bar.getAttribute('aria-labelledby') ?? '');
    expect(name?.textContent).toContain('Puntuación');
    expect([bar.min, bar.max, bar.step]).toEqual(['0', '12', '1']);
    const range = [...fixture.nativeElement.querySelectorAll('.score__range span')];
    expect(range.map((end: Element) => end.textContent)).toEqual(['0', '12']);
  });

  it('gives the score it is moved to, as a number', () => {
    bar.value = '7';
    bar.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    expect(host.control.value).toBe(7);
    expect(text()).toContain('7/12');
    expect(text()).not.toContain('Sin puntuar');
    expect(bar.getAttribute('aria-valuetext')).toBe('7 de 12');
  });

  it('gives a 0 when it is tapped at its start', () => {
    bar.click();
    fixture.detectChanges();

    expect(host.control.value).toBe(0);
    expect(text()).toContain('0/12');
  });

  // Browsers send no click for a finger on a range control.
  it('gives a 0 when a finger is lifted at its start', () => {
    pointer('pointerdown');
    pointer('pointerup');

    expect(bar.getAttribute('aria-valuetext')).toBe('0 de 12');
  });

  it('is still not scored after a tap on its name', () => {
    fixture.nativeElement.querySelector('.score__label').click();
    fixture.detectChanges();

    expect(host.control.value).toBeNull();
  });

  it('is still not scored after a right click, a drag from elsewhere or a scroll', () => {
    pointer('pointerdown', 2);
    pointer('pointerup', 2);
    expect(host.control.value).toBeNull();

    pointer('pointerup');
    expect(host.control.value).toBeNull();

    pointer('pointerdown');
    pointer('pointercancel');
    pointer('pointerup');
    expect(host.control.value).toBeNull();
  });

  it.each(['Home', 'ArrowLeft', 'ArrowDown', 'PageDown'])('gives a 0 with the key %s', (key) => {
    press(key);

    expect(host.control.value).toBe(0);
  });

  it('is still not scored after passing over it with the keyboard', () => {
    press('Tab');
    bar.dispatchEvent(new Event('blur'));

    expect(host.control.value).toBeNull();
    expect(host.control.touched).toBe(true);
  });

  it('keeps the score when it is tapped again', () => {
    host.control.setValue(5);
    fixture.detectChanges();
    bar.click();
    press('Home');

    expect(host.control.value).toBe(5);
  });

  it('shows the score it is given, also a 0, and can be emptied', () => {
    host.control.setValue(0);
    fixture.detectChanges();
    expect(text()).toContain('0/12');

    host.control.setValue(9);
    fixture.detectChanges();
    expect(bar.value).toBe('9');

    host.control.setValue(null);
    fixture.detectChanges();
    expect(bar.value).toBe('0');
    expect(text()).toContain('Sin puntuar');
  });

  it('describes its error', () => {
    expect(bar.getAttribute('aria-invalid')).toBe('true');
    const id = bar.getAttribute('aria-describedby')!;
    expect(fixture.nativeElement.querySelector(`#${id}`).textContent).toContain(
      'Puntúa esta sección.',
    );
  });

  it('can be disabled', () => {
    host.control.disable();
    fixture.detectChanges();

    expect(bar.disabled).toBe(true);
  });
});
