import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of, throwError } from 'rxjs';

import { ApiError, toApiError } from '../../../core/api/api-error';
import { CompetitionsApiService } from '../../../core/api/competitions-api.service';
import type { CompetitionDetail } from '../../../core/api/competitions-api.service';
import { DetailsStepComponent } from './details-step.component';

function detailFixture(overrides: Partial<CompetitionDetail> = {}): CompetitionDetail {
  return {
    id: 'c1',
    name: 'Golden Ale Cup',
    venue: 'Town Hall',
    startDate: '2026-08-01',
    endDate: '2026-08-02',
    description: null,
    logoUrl: null,
    entryLimit: null,
    pricePerBeerCents: null,
    registrationStart: null,
    registrationEnd: null,
    state: 'Draft',
    slug: null,
    ...overrides,
  };
}

describe('DetailsStepComponent', () => {
  let fakeApi: { create: jest.Mock; update: jest.Mock; getById: jest.Mock };

  beforeEach(() => {
    fakeApi = { create: jest.fn(), update: jest.fn(), getById: jest.fn() };
    TestBed.configureTestingModule({
      providers: [{ provide: CompetitionsApiService, useValue: fakeApi }, provideRouter([])],
    });
  });

  function createComponent(initialValue: CompetitionDetail | null = detailFixture()) {
    const fixture = TestBed.createComponent(DetailsStepComponent);
    fixture.componentRef.setInput('competitionId', 'c1');
    fixture.componentRef.setInput('initialValue', initialValue);
    fixture.detectChanges();
    return fixture;
  }

  // The shared three-zone bar (bp-step-actions) — Atrás | the step's own action |
  // forward. Previously each step rendered its own two-slot bar and they had drifted apart.
  it('renders the shared bar: Atrás, its own centre action, and Siguiente', () => {
    const fixture = createComponent();

    const buttons = [...fixture.nativeElement.querySelectorAll('.step-actions button')].map(
      (button: HTMLButtonElement) => button.textContent?.trim(),
    );
    expect(buttons).toEqual(['Atrás', 'Guardar borrador', 'Siguiente']);
  });

  it('calls update() with the full accumulated form state (basics + details) on Save Draft', () => {
    fakeApi.update.mockReturnValue(of(detailFixture()));
    const fixture = createComponent();
    fixture.componentInstance['form'].setValue({
      description: 'A friendly local competition',
      logoUrl: 'https://example.com/logo.png',
      entryLimit: 40,
      registrationStart: '2026-06-01',
      registrationEnd: '2026-07-01',
      pricePerBeer: '',
    });

    fixture.componentInstance['onSaveDraft']();

    expect(fakeApi.update).toHaveBeenCalledWith('c1', {
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
      description: 'A friendly local competition',
      logoUrl: 'https://example.com/logo.png',
      entryLimit: 40,
      registrationStart: '2026-06-01',
      registrationEnd: '2026-07-01',
    });
  });

  it('allows Save Draft with all optional fields blank', () => {
    fakeApi.update.mockReturnValue(of(detailFixture()));
    const fixture = createComponent();

    // The bottom bar renders "Atrás" before "Siguiente" — target the submit button specifically
    // rather than the first <button> in DOM order.
    const button = fixture.nativeElement.querySelector(
      'button[type="submit"]',
    ) as HTMLButtonElement;
    expect(button.disabled).toBe(false);

    fixture.componentInstance['onSaveDraft']();

    expect(fakeApi.update).toHaveBeenCalledWith('c1', {
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
      description: undefined,
      logoUrl: undefined,
      entryLimit: undefined,
      registrationStart: undefined,
      registrationEnd: undefined,
    });
  });

  it('never disables "Siguiente" on validation — an invalid entryLimit is left unsaved and the step advances anyway', () => {
    const fixture = createComponent();
    fixture.componentInstance['form'].patchValue({ entryLimit: 0 });
    fixture.detectChanges();

    const button = fixture.nativeElement.querySelector(
      'button[type="submit"]',
    ) as HTMLButtonElement;
    expect(button.disabled).toBe(false);

    const emitted: CompetitionDetail[] = [];
    fixture.componentInstance.saved.subscribe((value) => emitted.push(value));

    fixture.componentInstance['onSaveDraft']();

    expect(fakeApi.update).not.toHaveBeenCalled();
    expect(emitted).toEqual([detailFixture()]);
  });

  it('never disables "Siguiente" when registrationEnd is before registrationStart — advances without saving instead', () => {
    const fixture = createComponent();
    fixture.componentInstance['form'].patchValue({
      registrationStart: '2026-07-01',
      registrationEnd: '2026-06-01',
    });
    fixture.detectChanges();

    const button = fixture.nativeElement.querySelector(
      'button[type="submit"]',
    ) as HTMLButtonElement;
    expect(button.disabled).toBe(false);

    const emitted: CompetitionDetail[] = [];
    fixture.componentInstance.saved.subscribe((value) => emitted.push(value));

    fixture.componentInstance['onSaveDraft']();

    expect(fakeApi.update).not.toHaveBeenCalled();
    expect(emitted).toEqual([detailFixture()]);
  });

  it('emits saved instead of navigating directly — the wizard shell now owns advancing past this step', () => {
    fakeApi.update.mockReturnValue(of(detailFixture()));
    const fixture = createComponent();
    const router = TestBed.inject(Router);
    const navigateSpy = jest.spyOn(router, 'navigateByUrl');

    fixture.componentInstance['onSaveDraft']();

    expect(navigateSpy).not.toHaveBeenCalled();
  });

  it('emits saved with the API response on success', () => {
    const detail = detailFixture({ description: 'A friendly local competition' });
    fakeApi.update.mockReturnValue(of(detail));
    const fixture = createComponent();
    const emitted: CompetitionDetail[] = [];
    fixture.componentInstance.saved.subscribe((value) => emitted.push(value));

    fixture.componentInstance['onSaveDraft']();

    expect(emitted).toEqual([detail]);
  });

  it('emits back when "Atrás" is clicked', () => {
    const fixture = createComponent();
    const emitted: void[] = [];
    fixture.componentInstance.back.subscribe(() => emitted.push(undefined));

    const buttons = [...fixture.nativeElement.querySelectorAll('button')] as HTMLButtonElement[];
    const backButton = buttons.find((button) => button.textContent?.trim() === 'Atrás');
    backButton?.click();

    expect(emitted.length).toBe(1);
  });

  it('surfaces an ApiError banner and stays on the page instead of navigating away', () => {
    fakeApi.update.mockReturnValue(
      throwError(() => new ApiError({ status: 500, title: 'Something went wrong', urn: null })),
    );
    const fixture = createComponent();
    const router = TestBed.inject(Router);
    const navigateSpy = jest.spyOn(router, 'navigateByUrl');

    fixture.componentInstance['onSaveDraft']();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).not.toContain('Something went wrong');
    expect(fixture.nativeElement.textContent).toContain('Algo ha fallado en el servidor');
    expect(navigateSpy).not.toHaveBeenCalled();
  });

  it('prefills the form from initialValue (resume-with-data)', () => {
    const fixture = createComponent(
      detailFixture({
        description: 'A friendly local competition',
        logoUrl: 'https://example.com/logo.png',
        entryLimit: 40,
        registrationStart: '2026-06-01',
        registrationEnd: '2026-07-01',
      }),
    );

    expect(fixture.componentInstance['form'].getRawValue()).toEqual({
      description: 'A friendly local competition',
      logoUrl: 'https://example.com/logo.png',
      entryLimit: 40,
      registrationStart: '2026-06-01',
      registrationEnd: '2026-07-01',
      pricePerBeer: '',
    });
  });

  it('emits dirtyChange(false) when the form is populated from initialValue (patchValue never marks a control dirty)', () => {
    const emitted: boolean[] = [];
    const fixture = TestBed.createComponent(DetailsStepComponent);
    fixture.componentInstance.dirtyChange.subscribe((value) => emitted.push(value));
    fixture.componentRef.setInput('competitionId', 'c1');
    fixture.componentRef.setInput('initialValue', detailFixture());
    fixture.detectChanges();

    expect(emitted).toEqual([false]);
  });

  it('emits dirtyChange(true) after the organizer edits a field', () => {
    const fixture = createComponent();
    const emitted: boolean[] = [];
    fixture.componentInstance.dirtyChange.subscribe((value) => emitted.push(value));

    const logoInput = fixture.nativeElement.querySelector('input#details-logo') as HTMLInputElement;
    logoInput.value = 'https://example.com/new-logo.png';
    logoInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    expect(emitted).toEqual([true]);
    expect(fixture.componentInstance['form'].dirty).toBe(true);
  });

  // FR-061 / Session 2026-09-19 clarification: read-only wizard once InEvaluation/Finalized.
  it('names the registration date that a published competition cannot lose (FR-185)', () => {
    fakeApi.update.mockReturnValue(
      throwError(() =>
        toApiError(409, {
          type: 'urn:birrapoint:publication-incomplete',
          title: 'Publication incomplete',
          missing: ['registrationEnd'],
        }),
      ),
    );
    const fixture = createComponent();

    (fixture.nativeElement as Element).querySelector('form')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain(
      'Una competición publicada necesita la fecha de fin de inscripciones.',
    );
  });

  describe('readOnly', () => {
    function createReadOnlyComponent(initialValue: CompetitionDetail | null = detailFixture()) {
      const fixture = TestBed.createComponent(DetailsStepComponent);
      fixture.componentRef.setInput('competitionId', 'c1');
      fixture.componentRef.setInput('initialValue', initialValue);
      fixture.componentRef.setInput('readOnly', true);
      fixture.detectChanges();
      return fixture;
    }

    it('disables the form while still displaying the prefilled values', () => {
      const fixture = createReadOnlyComponent(
        detailFixture({ description: 'A friendly local competition', entryLimit: 40 }),
      );

      expect(fixture.componentInstance['form'].disabled).toBe(true);
      expect(fixture.componentInstance['form'].getRawValue().description).toBe(
        'A friendly local competition',
      );
      const descriptionField = fixture.nativeElement.querySelector(
        'textarea#details-description',
      ) as HTMLTextAreaElement;
      expect(descriptionField.disabled).toBe(true);
    });

    it('hides "Guardar borrador"', () => {
      const fixture = createReadOnlyComponent();

      const buttons = [...fixture.nativeElement.querySelectorAll('.step-actions button')].map(
        (button: HTMLButtonElement) => button.textContent?.trim(),
      );
      expect(buttons).toEqual(['Atrás', 'Siguiente']);
    });

    it('advances by emitting saved with the current initialValue, without calling the API', () => {
      const detail = detailFixture({ description: 'Kept as-is' });
      const fixture = createReadOnlyComponent(detail);
      const emitted: CompetitionDetail[] = [];
      fixture.componentInstance.saved.subscribe((value) => emitted.push(value));

      fixture.componentInstance['onSaveDraft']();

      expect(fakeApi.update).not.toHaveBeenCalled();
      expect(emitted).toEqual([detail]);
    });
  });

  describe('price per beer (US68)', () => {
    const priceInput = (fixture: ReturnType<typeof createComponent>) =>
      fixture.nativeElement.querySelector('#details-price') as HTMLInputElement;

    function type(fixture: ReturnType<typeof createComponent>, value: string) {
      priceInput(fixture).value = value;
      priceInput(fixture).dispatchEvent(new Event('input'));
      fixture.detectChanges();
    }

    it('shows the saved price and sends the new one in cents (FR-289)', () => {
      fakeApi.update.mockReturnValue(of(detailFixture()));
      const fixture = createComponent(detailFixture({ pricePerBeerCents: 850 }));
      expect(priceInput(fixture).value).toBe('8,50');

      type(fixture, '12,30');
      fixture.componentInstance['onSaveDraft']();

      expect(fakeApi.update).toHaveBeenCalledWith(
        'c1',
        expect.objectContaining({ pricePerBeerCents: 1230 }),
      );
    });

    it('does not move on with a price that would be lost', () => {
      const fixture = createComponent();
      const emitted: CompetitionDetail[] = [];
      fixture.componentInstance.saved.subscribe((value) => emitted.push(value));

      type(fixture, '0,20');
      fixture.componentInstance['onSaveDraft']();

      expect(fakeApi.update).not.toHaveBeenCalled();
      expect(emitted).toEqual([]);
      expect(fixture.nativeElement.textContent).toContain('entre 0,50 € y 500 €');
    });

    it('does not lose a valid new price because another field is invalid', () => {
      const fixture = createComponent();
      document.body.appendChild(fixture.nativeElement);
      const emitted: CompetitionDetail[] = [];
      fixture.componentInstance.saved.subscribe((value) => emitted.push(value));

      type(fixture, '8,50');
      fixture.componentInstance['form'].patchValue({
        registrationStart: '2026-07-01',
        registrationEnd: '2026-06-01',
      });
      fixture.detectChanges();
      fixture.componentInstance['onSaveDraft']();

      expect(emitted).toEqual([]);
      expect(document.activeElement?.id).toBe('details-reg-end');
      fixture.nativeElement.remove();
    });

    it.each([
      ['payment-account-required', 'cuenta de Stripe', true],
      ['price-locked', 'ya hay cervezas inscritas o pendientes de pago', false],
    ])('explains %s (FR-290, FR-291)', (urn, message, linksToAccount) => {
      fakeApi.update.mockReturnValue(
        throwError(() => toApiError(409, { type: `urn:birrapoint:${urn}`, title: 'x' })),
      );
      const fixture = createComponent();

      type(fixture, '8,50');
      fixture.componentInstance['onSaveDraft']();
      fixture.detectChanges();

      const alert = fixture.nativeElement.querySelector('[role="alert"]') as HTMLElement;
      expect(alert.textContent).toContain(message);
      expect(!!alert.querySelector('a[href="/organizer/payments"]')).toBe(linksToAccount);
    });
  });

  it('keeps the form editable and "Guardar borrador" visible when readOnly is false (default)', () => {
    const fixture = createComponent();

    expect(fixture.componentInstance['form'].disabled).toBe(false);
    const buttons = [...fixture.nativeElement.querySelectorAll('.step-actions button')].map(
      (button: HTMLButtonElement) => button.textContent?.trim(),
    );
    expect(buttons).toEqual(['Atrás', 'Guardar borrador', 'Siguiente']);
  });
});
