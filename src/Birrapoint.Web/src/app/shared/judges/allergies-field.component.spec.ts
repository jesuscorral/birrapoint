import { TestBed } from '@angular/core/testing';

import { emptyAllergyDraft } from './allergies';
import type { AllergyDraft } from './allergies';
import { AllergiesFieldComponent } from './allergies-field.component';

describe('AllergiesFieldComponent', () => {
  function render(value: AllergyDraft = emptyAllergyDraft()) {
    const fixture = TestBed.createComponent(AllergiesFieldComponent);
    fixture.componentRef.setInput('value', value);
    fixture.componentRef.setInput('idPrefix', 'a');
    fixture.componentInstance.valueChange.subscribe((next) =>
      fixture.componentRef.setInput('value', next),
    );
    fixture.detectChanges();
    return fixture;
  }

  const element = (fixture: ReturnType<typeof render>) => fixture.nativeElement as HTMLElement;
  const consent = (fixture: ReturnType<typeof render>) =>
    element(fixture).querySelector<HTMLInputElement>('#a-consent');

  it('offers the 14 allergens in Spanish and says why and who sees the answer (FR-251, FR-252)', () => {
    const fixture = render();
    const root = element(fixture);

    expect(root.querySelector('fieldset legend')?.textContent).toContain(
      'Alergias e intolerancias',
    );
    expect(root.querySelectorAll('input[type="checkbox"]')).toHaveLength(14);
    for (const name of ['Cereales que contienen gluten', 'Frutos de cáscara', 'Altramuces']) {
      expect(root.textContent).toContain(name);
    }
    expect(root.textContent).toContain('opcional');
    expect(root.textContent).toContain('Solo la organización de este concurso');
    expect(root.querySelector<HTMLInputElement>('#a-other')?.maxLength).toBe(200);
  });

  it('asks for consent, unticked, only while something is declared (FR-253)', () => {
    const fixture = render();
    expect(consent(fixture)).toBeNull();

    const other = element(fixture).querySelector<HTMLInputElement>('#a-other')!;
    other.value = 'Histamina';
    other.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(consent(fixture)?.checked).toBe(false);

    consent(fixture)!.click();
    fixture.detectChanges();
    other.value = '';
    other.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(consent(fixture)).toBeNull();

    element(fixture).querySelector<HTMLInputElement>('#a-Gluten')!.click();
    fixture.detectChanges();
    expect(consent(fixture)?.checked).toBe(false);
  });
});
