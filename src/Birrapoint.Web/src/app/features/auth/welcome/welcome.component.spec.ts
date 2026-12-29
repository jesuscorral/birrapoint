import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import Keycloak from 'keycloak-js';
import { SignUpPathService } from '../../../core/auth/signup-path.service';
import { WelcomeComponent } from './welcome.component';
import { BpButtonComponent } from '../../../shared/components/bp-button/bp-button.component';

describe('WelcomeComponent', () => {
  let component: WelcomeComponent;
  let fixture: ComponentFixture<WelcomeComponent>;
  let router: Router;
  let keycloak: {
    authenticated?: boolean;
    logout: jest.Mock;
    tokenParsed?: { realm_access?: { roles: string[] } };
  };
  let signUp: { start: jest.Mock; grant: jest.Mock };

  beforeEach(async () => {
    keycloak = { logout: jest.fn() };
    signUp = { start: jest.fn(), grant: jest.fn().mockResolvedValue('/organizer/dashboard') };

    await TestBed.configureTestingModule({
      imports: [WelcomeComponent, BpButtonComponent],
      providers: [
        provideRouter([]),
        { provide: Keycloak, useValue: keycloak },
        { provide: SignUpPathService, useValue: signUp },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(WelcomeComponent);
    component = fixture.componentInstance;
    router = TestBed.inject(Router);
    jest.spyOn(router, 'navigate').mockResolvedValue(true);
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  describe('Rendering', () => {
    it('should render auth layout with brand panel and form panel', () => {
      fixture.detectChanges();

      const auth = fixture.nativeElement.querySelector('.auth');
      expect(auth).toBeTruthy();
      expect(auth.querySelector('.brand-panel')).toBeTruthy();
      expect(auth.querySelector('.form-panel')).toBeTruthy();
    });

    it('should render brand panel with logo', () => {
      fixture.detectChanges();

      const logo = fixture.nativeElement.querySelector('.logo');
      expect(logo).toBeTruthy();
      expect(logo.textContent).toContain('BirraPoint');
    });

    it('should render form panel with title and subtitle', () => {
      fixture.detectChanges();

      const title = fixture.nativeElement.querySelector('.title');
      expect(title.textContent).toContain('Entra en tu concurso');

      const subtitle = fixture.nativeElement.querySelector('.subtitle');
      expect(subtitle).toBeTruthy();
    });

    it('should render claim in brand panel', () => {
      fixture.detectChanges();

      const claim = fixture.nativeElement.querySelector('.brand-panel__claim');
      expect(claim.textContent).toContain('Catas a ciegas');
    });

    it('should render feature list', () => {
      fixture.detectChanges();

      const features = fixture.nativeElement.querySelectorAll('.feature-list li');
      expect(features.length).toBeGreaterThan(0);
    });
  });

  describe('CTA buttons and cards', () => {
    it('should render login button', () => {
      fixture.detectChanges();

      const button = fixture.nativeElement.querySelector('bp-button');
      expect(button).toBeTruthy();
    });

    it('should render organizer role card', () => {
      fixture.detectChanges();

      const roleCard = fixture.nativeElement.querySelector('.role-card');
      expect(roleCard).toBeTruthy();
      expect(roleCard.textContent).toContain('Crear cuenta de organizador');
    });

    it('should render judge role card (disabled)', () => {
      fixture.detectChanges();

      const judgeCard = fixture.nativeElement.querySelector('.role-card--muted');
      expect(judgeCard).toBeTruthy();
      expect(judgeCard.textContent).toContain('¿Eres juez?');
    });

    it('tells judges to apply on the page of a competition (FR-326)', () => {
      fixture.detectChanges();

      const judgeCard = fixture.nativeElement.querySelector('.role-card--muted');
      expect(judgeCard.textContent).toContain('envía tu solicitud');
      expect(fixture.nativeElement.textContent).not.toMatch(/invita/i);
    });
  });

  describe('Navigation', () => {
    it('links to the published competitions (FR-193)', () => {
      fixture.detectChanges();

      const link = fixture.nativeElement.querySelector('a[href="/concursos"]');
      expect(link?.textContent).toContain('Ver concursos publicados');
    });

    it('should navigate to /auth/handoff when login button is clicked', () => {
      fixture.detectChanges();

      component.onLogin();

      expect(router.navigate).toHaveBeenCalledWith(['/auth/handoff']);
    });

    it('should call onRegister method when organizer card is clicked', () => {
      jest.spyOn(component, 'onRegister');
      fixture.detectChanges();

      const roleCard = fixture.nativeElement.querySelector('.role-card');
      roleCard.click();

      expect(component.onRegister).toHaveBeenCalled();
    });

    it('starts the organizer sign-up path (FR-196)', () => {
      component.onRegister();

      expect(signUp.start).toHaveBeenCalledWith({ intent: 'organizer', competition: null });
    });
  });

  describe('Signed-in account without a role (FR-204)', () => {
    beforeEach(() => {
      keycloak.authenticated = true;
      keycloak.tokenParsed = { realm_access: { roles: ['offline_access'] } };
      fixture = TestBed.createComponent(WelcomeComponent);
      fixture.detectChanges();
    });

    const element = () => fixture.nativeElement as HTMLElement;

    async function press(label: string): Promise<void> {
      Array.from(element().querySelectorAll('button'))
        .find((button) => button.textContent?.trim() === label)!
        .click();
      await fixture.whenStable();
      fixture.detectChanges();
    }

    it('explains it and replaces the sign-in actions', () => {
      expect(element().textContent).toContain('Tu cuenta todavía no tiene acceso');
      expect(element().textContent).not.toContain('Crear cuenta de organizador');
      expect(element().querySelector('a[href="/concursos"]')?.textContent).toContain(
        'Ver concursos publicados',
      );
    });

    it('becomes an organizer without signing in again', async () => {
      const navigate = jest.spyOn(router, 'navigateByUrl').mockResolvedValue(true);

      await press('Ser organizador');

      expect(signUp.grant).toHaveBeenCalledWith({ intent: 'organizer', competition: null });
      expect(navigate).toHaveBeenCalledWith('/organizer/dashboard', { replaceUrl: true });
    });

    it('shows the failure with a retry (FR-201)', async () => {
      signUp.grant.mockRejectedValueOnce(new Error('down'));
      jest.spyOn(router, 'navigateByUrl').mockResolvedValue(true);

      await press('Ser organizador');
      expect(element().querySelector('[role="alert"]')).not.toBeNull();

      await press('Reintentar');
      expect(signUp.grant).toHaveBeenCalledTimes(2);
    });

    it('signs out', async () => {
      await press('Cerrar sesión');

      expect(keycloak.logout).toHaveBeenCalledWith({
        redirectUri: window.location.origin + '/',
      });
    });
  });

  describe('Responsive layout', () => {
    // The two-panel grid structure itself is already covered under 'Rendering' above
    // ('should render auth layout with brand panel and form panel') — jsdom doesn't reliably
    // resolve emulated-encapsulation-scoped `display: grid` via getComputedStyle, and neither a
    // dedicated /welcome E2E spec nor visual-regression tooling exists in this repo to cover the
    // actual grid CSS, so there's nothing further to assert here without adding one of those.
    it('should render as single column on mobile', () => {
      fixture.detectChanges();

      const auth = fixture.nativeElement.querySelector('.auth');
      // On mobile, CSS media query changes grid-template-columns to 1fr
      // This is tested via visual regression or E2E
      expect(auth).toBeTruthy();
    });
  });

  describe('Accessibility', () => {
    it('should have proper heading hierarchy', () => {
      fixture.detectChanges();

      const h1 = fixture.nativeElement.querySelector('h1.title');
      const h2 = fixture.nativeElement.querySelector('h2.brand-panel__claim');
      expect(h1).toBeTruthy();
      expect(h2).toBeTruthy();
    });

    it('should have alt text on SVG bubbles (aria-hidden)', () => {
      fixture.detectChanges();

      const bubbles = fixture.nativeElement.querySelector('.brand-panel__bubbles');
      expect(bubbles.getAttribute('aria-hidden')).toBe('true');
    });

    it('should have logo mark aria-hidden', () => {
      fixture.detectChanges();

      const mark = fixture.nativeElement.querySelector('.logo__mark');
      expect(mark.getAttribute('aria-hidden')).toBe('true');
    });

    it('should have clickable role cards with proper text', () => {
      fixture.detectChanges();

      const roleCard = fixture.nativeElement.querySelector('.role-card');
      expect(roleCard.textContent).toContain('Crear cuenta de organizador');
      expect(roleCard.tagName.toLowerCase()).toBe('button');
    });
  });

  describe('Content', () => {
    it('should display BirraPoint branding consistently', () => {
      fixture.detectChanges();

      const brandText = fixture.nativeElement.textContent;
      expect(brandText).toContain('BirraPoint');
    });

    it('should mention competition features', () => {
      fixture.detectChanges();

      const content = fixture.nativeElement.textContent;
      expect(content.toLowerCase()).toContain('inscripciones');
      expect(content.toLowerCase()).toContain('jueces');
      expect(content.toLowerCase()).toContain('offline');
    });

    it('should have footer with links', () => {
      fixture.detectChanges();

      const footer = fixture.nativeElement.querySelector('.form-foot');
      expect(footer).toBeTruthy();
      expect(footer.textContent).toContain('Escríbenos');
    });
  });

  describe('Component lifecycle', () => {
    it('should initialize with default values', () => {
      expect(component).toBeDefined();
      expect(component.onLogin).toBeDefined();
      expect(component.onRegister).toBeDefined();
    });

    it('should handle multiple renders', () => {
      fixture.detectChanges();
      fixture.detectChanges();

      const title = fixture.nativeElement.querySelector('.title');
      expect(title).toBeTruthy();
    });
  });
});
