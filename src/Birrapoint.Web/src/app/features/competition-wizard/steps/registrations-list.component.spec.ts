import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { Subject, throwError } from 'rxjs';

import { EntriesApiService } from '../../../core/api/entries-api.service';
import type { Registration } from '../../../core/api/entries-api.service';
import { downloadBlob } from '../../../shared/download-blob';
import { RegistrationsListComponent } from './registrations-list.component';

jest.mock('../../../shared/download-blob', () => ({ downloadBlob: jest.fn() }));

function registration(id: string, changes: Partial<Registration> = {}): Registration {
  return {
    id,
    blindCode: id.toUpperCase(),
    brewerName: 'Ana Gómez',
    brewerEmail: 'ana@brew.example',
    beerName: 'Lúpulo Feroz',
    categoryName: 'Lupuladas',
    styleCode: '21A',
    styleName: 'American IPA',
    status: 'Registered',
    paymentStatus: 'Paid',
    ...changes,
  };
}

const LIST = [
  registration('k7q2'),
  registration('m3x9', {
    brewerName: 'Luis Ruiz',
    brewerEmail: 'luis@brew.example',
    beerName: 'Noche Cerrada',
    categoryName: 'Oscuras',
    styleCode: '20C',
    styleName: 'Imperial Stout',
    status: 'PendingPayment',
    paymentStatus: 'Pending',
  }),
  registration('p1z4', {
    beerName: null,
    categoryName: null,
    status: 'Withdrawn',
    paymentStatus: 'RefundDue',
  }),
];

describe('RegistrationsListComponent', () => {
  let exportRegistrations: jest.Mock;
  let fixture: ComponentFixture<RegistrationsListComponent>;
  let element: HTMLElement;

  beforeEach(() => {
    jest.mocked(downloadBlob).mockClear();
    exportRegistrations = jest.fn();
    TestBed.configureTestingModule({
      providers: [{ provide: EntriesApiService, useValue: { exportRegistrations } }],
    });
    fixture = TestBed.createComponent(RegistrationsListComponent);
    fixture.componentRef.setInput('competitionId', 'c1');
    fixture.componentRef.setInput('registrations', LIST);
    element = fixture.nativeElement as HTMLElement;
    document.body.appendChild(element);
    fixture.detectChanges();
  });

  const codes = () =>
    [...element.querySelectorAll('tbody th')].map((cell) => cell.textContent?.trim());
  const button = (label: string) =>
    [...element.querySelectorAll('button')].find((b) => b.textContent?.trim() === label);
  const count = () => element.querySelector('[role="status"]')?.textContent?.trim();

  function field<T extends HTMLElement>(label: string): T {
    const found = [...element.querySelectorAll('label')].find(
      (l) => l.textContent?.trim() === label,
    );
    return element.querySelector<T>(`#${found!.htmlFor}`)!;
  }

  function search(text: string) {
    const input = field<HTMLInputElement>('Buscar');
    input.value = text;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function choose(label: string, option: string) {
    const select = field<HTMLSelectElement>(label);
    select.value = [...select.options].find((o) => o.textContent?.trim() === option)!.value;
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  it('shows the brewer, the beer and both statuses of every entry (FR-338)', () => {
    const cells = [...element.querySelectorAll('tbody tr')].map((row) =>
      [...row.children].map((c) => c.textContent?.replace(/\s+/g, ' ').trim()),
    );

    expect(cells).toEqual([
      [
        'K7Q2',
        'Ana Gómez ana@brew.example',
        'Lúpulo Feroz',
        'Lupuladas',
        '21A — American IPA',
        'Inscrita',
        'Pagado',
      ],
      [
        'M3X9',
        'Luis Ruiz luis@brew.example',
        'Noche Cerrada',
        'Oscuras',
        '20C — Imperial Stout',
        'Pendiente de pago',
        'Pendiente',
      ],
      [
        'P1Z4',
        'Ana Gómez ana@brew.example',
        '—',
        '—',
        '21A — American IPA',
        'Retirada',
        'Pendiente de devolver',
      ],
    ]);
    expect(count()).toBe('Se muestran 3 de 3 cervezas.');
  });

  it.each([
    ['m3x', ['M3X9']],
    ['gomez', ['K7Q2', 'P1Z4']],
    ['LUIS@', ['M3X9']],
    ['lupulo', ['K7Q2']],
  ])(
    'finds "%s" in the code, the brewer or the beer, without accents or case',
    (text, expected) => {
      search(text);

      expect(codes()).toEqual(expected);
    },
  );

  it.each([
    ['Categoría', 'Oscuras', ['M3X9']],
    ['Estilo', '21A — American IPA', ['K7Q2', 'P1Z4']],
    ['Estado', 'Retirada', ['P1Z4']],
    ['Pago', 'Pendiente', ['M3X9']],
  ])('filters by %s', (label, option, expected) => {
    choose(label, option);

    expect(codes()).toEqual(expected);
  });

  it('combines the filters, announces the count and clears them all at once (FR-340)', () => {
    expect(button('Quitar filtros')).toBeUndefined();
    choose('Estilo', '21A — American IPA');
    choose('Estado', 'Inscrita');

    expect(codes()).toEqual(['K7Q2']);
    expect(count()).toBe('Se muestran 1 de 3 cervezas.');

    search('nadie');
    expect(element.textContent).toContain('Ninguna cerveza cumple los filtros');
    expect(element.textContent).not.toContain('Todavía no hay cervezas');

    button('Quitar filtros')!.click();
    fixture.detectChanges();

    expect(codes()).toHaveLength(3);
    expect(field<HTMLInputElement>('Buscar').value).toBe('');
    expect(field<HTMLSelectElement>('Estilo').value).toBe('');
    expect(document.activeElement).toBe(field('Buscar'));
  });

  it('downloads every entry whatever the filters, once per press, and says so (FR-342)', () => {
    const answer = new Subject<Blob>();
    exportRegistrations.mockReturnValue(answer);
    search('nadie');

    expect(element.textContent).toContain('también las que ocultan los filtros');
    expect(element.textContent).toContain('no debe llegar a los jueces');
    button('Descargar todas en Excel')!.click();
    fixture.detectChanges();
    element.querySelector<HTMLButtonElement>('.export button')!.click();
    const file = new Blob(['x']);
    answer.next(file);
    answer.complete();

    expect(exportRegistrations).toHaveBeenCalledTimes(1);
    expect(exportRegistrations).toHaveBeenCalledWith('c1');
    expect(downloadBlob).toHaveBeenCalledWith(file, 'inscripciones.xlsx');
  });

  it('says when the file does not arrive, and can try again', () => {
    exportRegistrations.mockReturnValue(throwError(() => new Error('offline')));
    button('Descargar todas en Excel')!.click();
    fixture.detectChanges();

    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'No se ha podido descargar',
    );

    exportRegistrations.mockReturnValue(new Subject());
    button('Descargar todas en Excel')!.click();
    fixture.detectChanges();

    expect(exportRegistrations).toHaveBeenCalledTimes(2);
    expect(element.querySelector('[role="alert"]')?.textContent?.trim()).toBe('');
  });
});
