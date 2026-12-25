import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import Keycloak from 'keycloak-js';

import { SignUpPathService } from '../../../core/auth/signup-path.service';
import { AuthReturnComponent } from './auth-return.component';

describe('AuthReturnComponent', () => {
  let signUp: { isStarted: jest.Mock; grant: jest.Mock; signIn: jest.Mock };
  let keycloak: { authenticated: boolean };
  let navigate: jest.SpyInstance;

  beforeEach(() => {
    signUp = {
      isStarted: jest.fn().mockReturnValue(true),
      grant: jest.fn().mockResolvedValue('/concursos/copa-dorada/juez'),
      signIn: jest.fn(),
    };
    keycloak = { authenticated: true };
  });

  async function render(query: Record<string, string>) {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: SignUpPathService, useValue: signUp },
        { provide: Keycloak, useValue: keycloak },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { queryParamMap: convertToParamMap(query) } },
        },
      ],
    });
    navigate = jest.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    const fixture = TestBed.createComponent(AuthReturnComponent);
    const element = fixture.nativeElement as HTMLElement;
    const settle = async () => {
      await fixture.whenStable();
      fixture.detectChanges();
    };
    const press = async (label: string) => {
      Array.from(element.querySelectorAll('button'))
        .find((button) => button.textContent?.trim() === label)!
        .click();
      await settle();
    };
    fixture.detectChanges();
    await settle();
    return { element, press };
  }

  const JUDGE_LINK = { intent: 'judge', competition: 'copa-dorada' };

  it('grants at once when this tab started the path, then navigates (FR-199)', async () => {
    await render(JUDGE_LINK);

    expect(signUp.grant).toHaveBeenCalledWith(JUDGE_LINK);
    expect(navigate).toHaveBeenCalledWith('/concursos/copa-dorada/juez', { replaceUrl: true });
  });

  it('asks for one confirmation that names the role otherwise (FR-199, SC-074)', async () => {
    signUp.isStarted.mockReturnValue(false);
    const { element, press } = await render(JUDGE_LINK);

    expect(signUp.grant).not.toHaveBeenCalled();
    expect(element.textContent).toContain('juez');

    await press('Confirmar');

    expect(signUp.grant).toHaveBeenCalledWith(JUDGE_LINK);
    expect(navigate).toHaveBeenCalled();
  });

  it.each([{ intent: 'admin' }, { intent: 'brewer' }] as Record<string, string>[])(
    'grants nothing for the invalid link %o',
    async (query) => {
      const { element } = await render(query);

      expect(element.textContent).toContain('Este enlace no es válido');
      expect(signUp.grant).not.toHaveBeenCalled();
    },
  );

  it('offers to sign in and continue when there is no session', async () => {
    keycloak.authenticated = false;
    const { press } = await render(JUDGE_LINK);

    expect(signUp.grant).not.toHaveBeenCalled();
    await press('Iniciar sesión');

    expect(signUp.signIn).toHaveBeenCalledWith(JUDGE_LINK);
  });

  it('shows the failure with a retry and goes nowhere (FR-201)', async () => {
    signUp.grant.mockRejectedValueOnce(new Error('down'));
    const { element, press } = await render(JUDGE_LINK);

    expect(element.querySelector('[role="alert"]')).not.toBeNull();
    expect(navigate).not.toHaveBeenCalled();

    await press('Reintentar');

    expect(signUp.grant).toHaveBeenCalledTimes(2);
    expect(navigate).toHaveBeenCalled();
  });

  it('announces progress in a live region', async () => {
    signUp.grant.mockReturnValue(new Promise<string>(() => undefined));
    const { element } = await render(JUDGE_LINK);

    expect(element.querySelector('[role="status"]')?.textContent).toContain('Activando');
  });
});
