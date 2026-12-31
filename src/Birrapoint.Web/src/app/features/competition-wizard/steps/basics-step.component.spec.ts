import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of, throwError } from 'rxjs';

import { ApiError, toApiError } from '../../../core/api/api-error';
import { CompetitionsApiService } from '../../../core/api/competitions-api.service';
import type { CompetitionDetail } from '../../../core/api/competitions-api.service';
import { BasicsStepComponent } from './basics-step.component';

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

function buttonWithText(root: Element, text: string): HTMLButtonElement {
  const match = [...root.querySelectorAll('button')].find(
    (button) => button.textContent?.trim() === text,
  );
  if (!match) {
    throw new Error(`No button with text "${text}" found`);
  }
  return match as HTMLButtonElement;
}

describe('BasicsStepComponent', () => {
  let fakeApi: { create: jest.Mock; update: jest.Mock; getById: jest.Mock };

  beforeEach(() => {
    fakeApi = { create: jest.fn(), update: jest.fn(), getById: jest.fn() };
    TestBed.configureTestingModule({
      providers: [{ provide: CompetitionsApiService, useValue: fakeApi }, provideRouter([])],
    });
  });

  function createComponent() {
    const fixture = TestBed.createComponent(BasicsStepComponent);
    fixture.detectChanges();
    return fixture;
  }

  // Step 1 is the only wizard step where "Siguiente" stays gated on validity — every later step
  // needs the competition id this step creates, so there is nowhere valid to navigate to without
  // it (see basics-step.component.ts).
  it('disables Next while required fields are empty or invalid', () => {
    const fixture = createComponent();
    const button = fixture.nativeElement.querySelector(
      'button[type="submit"]',
    ) as HTMLButtonElement;
    expect(button.disabled).toBe(true);

    fixture.componentInstance['form'].setValue({
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-02',
      endDate: '2026-08-01', // before startDate
    });
    fixture.detectChanges();
    expect(button.disabled).toBe(true);
  });

  it('enables Next once all fields are valid and endDate is on/after startDate', () => {
    const fixture = createComponent();
    fixture.componentInstance['form'].setValue({
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
    });
    fixture.detectChanges();

    const button = fixture.nativeElement.querySelector(
      'button[type="submit"]',
    ) as HTMLButtonElement;
    expect(button.disabled).toBe(false);
  });

  // The shared three-zone bar (bp-step-actions) — Atrás | the step's own action |
  // forward. Previously each step rendered its own two-slot bar and they had drifted apart.
  // Step 1 has no previous step, so the back zone is empty.
  it('renders the shared bar with "Guardar borrador" and "Siguiente" (step 1 has no previous step)', () => {
    const fixture = createComponent();

    const buttons = [...fixture.nativeElement.querySelectorAll('.step-actions button')].map(
      (button: HTMLButtonElement) => button.textContent?.trim(),
    );
    expect(buttons).toEqual(['Guardar borrador', 'Siguiente']);
  });

  it('calls create() with only the basics fields when there is no competition id yet', () => {
    fakeApi.create.mockReturnValue(of(detailFixture()));
    const fixture = createComponent();
    fixture.componentInstance['form'].setValue({
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
    });

    fixture.componentInstance['onNext']();

    expect(fakeApi.create).toHaveBeenCalledWith({
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
    });
    expect(fakeApi.update).not.toHaveBeenCalled();
  });

  it('calls update() merging previously-saved step-2 fields when editing an existing competition', () => {
    fakeApi.update.mockReturnValue(of(detailFixture()));
    const fixture = TestBed.createComponent(BasicsStepComponent);
    fixture.componentRef.setInput('competitionId', 'c1');
    fixture.componentRef.setInput(
      'initialValue',
      detailFixture({
        description: 'A friendly local competition',
        entryLimit: 40,
        pricePerBeerCents: 850,
      }),
    );
    fixture.detectChanges();

    fixture.componentInstance['onNext']();

    expect(fakeApi.update).toHaveBeenCalledWith('c1', {
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
      description: 'A friendly local competition',
      logoUrl: undefined,
      entryLimit: 40,
      pricePerBeerCents: 850,
      registrationStart: undefined,
      registrationEnd: undefined,
    });
  });

  it('emits saved with the API response on success', () => {
    const detail = detailFixture({ id: 'new-id' });
    fakeApi.create.mockReturnValue(of(detail));
    const fixture = createComponent();
    fixture.componentInstance['form'].setValue({
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
    });
    const emitted: CompetitionDetail[] = [];
    fixture.componentInstance.saved.subscribe((value) => emitted.push(value));

    fixture.componentInstance['onNext']();

    expect(emitted).toEqual([detail]);
  });

  it('surfaces a field-level ApiError inline instead of advancing', () => {
    fakeApi.create.mockReturnValue(
      throwError(
        () =>
          new ApiError({
            status: 400,
            title: 'Validation failed',
            urn: 'urn:birrapoint:validation',
            errors: { name: ['Name is already in use'] },
          }),
      ),
    );
    const fixture = createComponent();
    fixture.componentInstance['form'].setValue({
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
    });
    const emitted: CompetitionDetail[] = [];
    fixture.componentInstance.saved.subscribe((value) => emitted.push(value));

    fixture.componentInstance['onNext']();
    fixture.detectChanges();

    expect(emitted).toEqual([]);
    expect(fixture.nativeElement.querySelector('#basics-name-error')?.textContent).toContain(
      'Revisa el nombre',
    );
    expect(fixture.nativeElement.querySelector('[role="alert"]')).toBeNull();
  });

  it('says it in a notice when the rejected field is not on this step (FR-378)', () => {
    fakeApi.create.mockReturnValue(
      throwError(() =>
        toApiError(400, { type: 'urn:birrapoint:validation', errors: { entryLimit: ['English'] } }),
      ),
    );
    const fixture = createComponent();
    fixture.componentInstance['form'].setValue({
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
    });

    fixture.componentInstance['onNext']();
    fixture.detectChanges();

    const alert = fixture.nativeElement.querySelector('[role="alert"]') as HTMLElement;
    expect(alert.textContent).toContain('Hay datos que no son válidos');
    expect(alert.textContent).not.toContain('English');
  });

  it('explains in Spanish that the email must be verified (FR-280)', () => {
    fakeApi.create.mockReturnValue(
      throwError(
        () =>
          new ApiError({
            status: 409,
            title: 'Email not verified',
            urn: 'urn:birrapoint:email-not-verified',
            detail: 'Verify it to continue.',
          }),
      ),
    );
    const fixture = createComponent();
    fixture.componentInstance['form'].setValue({
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
    });

    fixture.componentInstance['onNext']();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Verifica tu dirección de correo');
  });

  // Leaving the wizard moved to the shell's own header link, guarded by the wizard's
  // unsaved-changes dialog. What remains here is the action bar's "Guardar borrador", which now
  // saves directly instead of only existing inside a leave-confirmation dialog.
  it('saves as a draft and navigates to the organizer dashboard on "Guardar borrador"', () => {
    fakeApi.create.mockReturnValue(of(detailFixture()));
    const fixture = createComponent();
    fixture.componentInstance['form'].setValue({
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
    });
    fixture.detectChanges();
    const router = TestBed.inject(Router);
    const navigateSpy = jest.spyOn(router, 'navigateByUrl');

    buttonWithText(fixture.nativeElement, 'Guardar borrador').click();

    expect(fakeApi.create).toHaveBeenCalledWith({
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
    });
    expect(navigateSpy).toHaveBeenCalledWith('/organizer/dashboard');
  });

  it('does not save or navigate on "Guardar borrador" while required fields are missing', () => {
    const fixture = createComponent();
    const router = TestBed.inject(Router);
    const navigateSpy = jest.spyOn(router, 'navigateByUrl');

    fixture.componentInstance['onSaveAndLeave']();

    expect(fakeApi.create).not.toHaveBeenCalled();
    expect(navigateSpy).not.toHaveBeenCalled();
  });

  it('renders the shared action bar: no Atrás on the first step, Siguiente on the right', () => {
    const fixture = createComponent();

    expect(fixture.nativeElement.querySelector('bp-step-actions')).not.toBeNull();
    const end = fixture.nativeElement.querySelector('.step-actions__zone--end') as HTMLElement;
    expect(end.textContent?.trim()).toBe('Siguiente');
    const start = fixture.nativeElement.querySelector('.step-actions__zone--start') as HTMLElement;
    expect(start.textContent?.trim()).toBe('');
  });

  it('prefills the form from initialValue (resume-with-data)', () => {
    const fixture = TestBed.createComponent(BasicsStepComponent);
    fixture.componentRef.setInput('initialValue', detailFixture());
    fixture.detectChanges();

    expect(fixture.componentInstance['form'].getRawValue()).toEqual({
      name: 'Golden Ale Cup',
      venue: 'Town Hall',
      startDate: '2026-08-01',
      endDate: '2026-08-02',
    });
  });

  it('emits dirtyChange(false) when the form is populated from initialValue (patchValue never marks a control dirty)', () => {
    const emitted: boolean[] = [];
    const fixture = TestBed.createComponent(BasicsStepComponent);
    fixture.componentInstance.dirtyChange.subscribe((value) => emitted.push(value));
    fixture.componentRef.setInput('initialValue', detailFixture());
    fixture.detectChanges();

    expect(emitted).toEqual([false]);
  });

  it('emits dirtyChange(true) after the organizer edits a field', () => {
    const fixture = createComponent();
    const emitted: boolean[] = [];
    fixture.componentInstance.dirtyChange.subscribe((value) => emitted.push(value));

    const nameInput = fixture.nativeElement.querySelector('input#basics-name') as HTMLInputElement;
    nameInput.value = 'A new name';
    nameInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    expect(emitted).toEqual([true]);
    expect(fixture.componentInstance['form'].dirty).toBe(true);
  });

  // FR-061 / Session 2026-09-19 clarification: the wizard is read-only once the competition is
  // InEvaluation or Finalized — every step keeps rendering its data, but every field is disabled
  // and "Siguiente" advances without persisting.
  describe('readOnly', () => {
    function createReadOnlyComponent(initialValue: CompetitionDetail | null = detailFixture()) {
      const fixture = TestBed.createComponent(BasicsStepComponent);
      fixture.componentRef.setInput('competitionId', 'c1');
      fixture.componentRef.setInput('initialValue', initialValue);
      fixture.componentRef.setInput('readOnly', true);
      fixture.detectChanges();
      return fixture;
    }

    it('disables the form while still displaying the prefilled values', () => {
      const fixture = createReadOnlyComponent();

      expect(fixture.componentInstance['form'].disabled).toBe(true);
      expect(fixture.componentInstance['form'].getRawValue()).toEqual({
        name: 'Golden Ale Cup',
        venue: 'Town Hall',
        startDate: '2026-08-01',
        endDate: '2026-08-02',
      });
      const nameInput = fixture.nativeElement.querySelector(
        'input#basics-name',
      ) as HTMLInputElement;
      expect(nameInput.disabled).toBe(true);
    });

    it('hides "Guardar borrador"', () => {
      const fixture = createReadOnlyComponent();

      const buttons = [...fixture.nativeElement.querySelectorAll('.step-actions button')].map(
        (button: HTMLButtonElement) => button.textContent?.trim(),
      );
      expect(buttons).toEqual(['Siguiente']);
    });

    it('does not disable "Siguiente" despite the form status being DISABLED', () => {
      const fixture = createReadOnlyComponent();

      const button = fixture.nativeElement.querySelector(
        'button[type="submit"]',
      ) as HTMLButtonElement;
      expect(button.disabled).toBe(false);
    });

    it('advances by emitting saved with the current initialValue, without calling the API', () => {
      const detail = detailFixture();
      const fixture = createReadOnlyComponent(detail);
      const emitted: CompetitionDetail[] = [];
      fixture.componentInstance.saved.subscribe((value) => emitted.push(value));

      fixture.componentInstance['onNext']();

      expect(fakeApi.create).not.toHaveBeenCalled();
      expect(fakeApi.update).not.toHaveBeenCalled();
      expect(emitted).toEqual([detail]);
    });

    it('does not emit saved when there is no initialValue yet', () => {
      const fixture = createReadOnlyComponent(null);
      const emitted: CompetitionDetail[] = [];
      fixture.componentInstance.saved.subscribe((value) => emitted.push(value));

      fixture.componentInstance['onNext']();

      expect(emitted).toEqual([]);
    });
  });

  // Guard: editable mode (the default) must keep behaving exactly as before.
  it('keeps the form editable and "Guardar borrador" visible when readOnly is false (default)', () => {
    const fixture = createComponent();

    expect(fixture.componentInstance['form'].disabled).toBe(false);
    const buttons = [...fixture.nativeElement.querySelectorAll('.step-actions button')].map(
      (button: HTMLButtonElement) => button.textContent?.trim(),
    );
    expect(buttons).toEqual(['Guardar borrador', 'Siguiente']);
  });
});
