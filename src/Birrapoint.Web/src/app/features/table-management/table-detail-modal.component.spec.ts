import { TestBed } from '@angular/core/testing';

import { TableDetailModalComponent } from './table-detail-modal.component';
import type {
  BeerDetailContent,
  JudgeDetailContent,
  TableOption,
} from './table-detail-modal.component';

const tables: TableOption[] = [
  { id: 't1', name: 'Mesa 1' },
  { id: 't2', name: 'Mesa 2' },
];

describe('TableDetailModalComponent', () => {
  function createComponent(
    content: BeerDetailContent | JudgeDetailContent,
    assignedTableIds: string[],
  ) {
    const fixture = TestBed.createComponent(TableDetailModalComponent);
    fixture.componentRef.setInput('content', content);
    fixture.componentRef.setInput('assignedTableIds', assignedTableIds);
    fixture.componentRef.setInput('tables', tables);
    fixture.detectChanges();
    return fixture;
  }

  it('shows beer detail content: blind code, style, real ABV% alongside the style ABV range, assigned table', () => {
    const beer: BeerDetailContent = {
      kind: 'beer',
      id: 'e1',
      blindCode: 'AB12',
      styleName: 'Munich Helles',
      competitionCategoryName: 'Estilos clásicos',
      bjcpCategoryNumber: '4',
      bjcpCategoryName: 'Pale Malty European Lager',
      abvPercent: 5.5,
      abvLow: 4.5,
      abvHigh: 7.5,
    };
    const fixture = createComponent(beer, ['t1']);

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('AB12');
    expect(text).toContain('Munich Helles');
    expect(text).toContain('5.5% (rango del estilo: 4.5–7.5%)');
    expect(text).toContain('Mesa 1');
    // Both category axes, the organizer-defined one and the BJCP taxonomy's own.
    expect(text).toContain('Estilos clásicos');
    expect(text).toContain('4 · Pale Malty European Lager');
  });

  it('omits both category rows when neither the competition nor the BJCP category is known', () => {
    const beer: BeerDetailContent = {
      kind: 'beer',
      id: 'e1',
      blindCode: 'AB12',
      styleName: 'Local style',
      competitionCategoryName: null,
      bjcpCategoryNumber: null,
      bjcpCategoryName: null,
      abvPercent: 6.2,
      abvLow: null,
      abvHigh: null,
    };
    const fixture = createComponent(beer, []);

    const text = fixture.nativeElement.textContent as string;
    expect(text).not.toContain('Category');
    expect(text).not.toContain('BJCP category');
  });

  it('shows only the real ABV%, omitting the range of the style, when abvLow and abvHigh are both null', () => {
    const beer: BeerDetailContent = {
      kind: 'beer',
      id: 'e1',
      blindCode: 'AB12',
      styleName: 'Local style',
      competitionCategoryName: null,
      bjcpCategoryNumber: null,
      bjcpCategoryName: null,
      abvPercent: 6.2,
      abvLow: null,
      abvHigh: null,
    };
    const fixture = createComponent(beer, []);

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('ABV');
    expect(text).toContain('6.2%');
    expect(text).not.toContain('rango del estilo');
    expect(text).toContain('Sin asignar');
  });

  it('shows judge detail content: name, email, assigned table', () => {
    const judge: JudgeDetailContent = {
      kind: 'judge',
      id: 'j1',
      displayName: 'Ada Lovelace',
      email: 'ada@example.com',
      allergies: null,
    };
    const fixture = createComponent(judge, ['t2']);

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Ada Lovelace');
    expect(text).toContain('ada@example.com');
    expect(text).toContain('Mesa 2');
    // no allergen/award/certification fields per the scope decision — nothing to assert missing
    // by name since none of those fields exist on the input type at all.
  });

  it('does not hardcode a single assigned table — joins every table the entity belongs to', () => {
    const judge: JudgeDetailContent = {
      kind: 'judge',
      id: 'j1',
      displayName: 'Ada Lovelace',
      email: 'ada@example.com',
      allergies: null,
    };
    const fixture = createComponent(judge, ['t1', 't2']);

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Mesa 1, Mesa 2');
  });

  it('emits closed when the Close button is clicked', () => {
    const judge: JudgeDetailContent = {
      kind: 'judge',
      id: 'j1',
      displayName: 'Ada',
      allergies: null,
      email: 'a@example.com',
    };
    const fixture = createComponent(judge, []);
    const closed = jest.fn();
    fixture.componentInstance.closed.subscribe(closed);

    const buttons = [...fixture.nativeElement.querySelectorAll('button')] as HTMLButtonElement[];
    buttons.find((b) => b.textContent?.trim() === 'Cerrar')!.click();

    expect(closed).toHaveBeenCalledTimes(1);
  });

  it('emits closed on Escape (keyboard-accessible close)', () => {
    const judge: JudgeDetailContent = {
      kind: 'judge',
      id: 'j1',
      displayName: 'Ada',
      allergies: null,
      email: 'a@example.com',
    };
    const fixture = createComponent(judge, []);
    const closed = jest.fn();
    fixture.componentInstance.closed.subscribe(closed);

    const panel = fixture.nativeElement.querySelector('.modal-panel') as HTMLElement;
    panel.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));

    expect(closed).toHaveBeenCalledTimes(1);
  });

  it('emits move with the selected table id (keyboard-accessible drag-drop equivalent)', () => {
    const judge: JudgeDetailContent = {
      kind: 'judge',
      id: 'j1',
      displayName: 'Ada',
      allergies: null,
      email: 'a@example.com',
    };
    const fixture = createComponent(judge, ['t1']);
    const move = jest.fn();
    fixture.componentInstance.move.subscribe(move);

    const select = fixture.nativeElement.querySelector('select') as HTMLSelectElement;
    select.value = 't2';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    const buttons = [...fixture.nativeElement.querySelectorAll('button')] as HTMLButtonElement[];
    buttons.find((b) => b.textContent?.trim() === 'Mover')!.click();

    expect(move).toHaveBeenCalledWith('t2');
  });

  it('emits move with null when moving back to no table', () => {
    const judge: JudgeDetailContent = {
      kind: 'judge',
      id: 'j1',
      displayName: 'Ada',
      allergies: null,
      email: 'a@example.com',
    };
    const fixture = createComponent(judge, ['t1']);
    const move = jest.fn();
    fixture.componentInstance.move.subscribe(move);

    const select = fixture.nativeElement.querySelector('select') as HTMLSelectElement;
    select.value = '';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    const buttons = [...fixture.nativeElement.querySelectorAll('button')] as HTMLButtonElement[];
    buttons.find((b) => b.textContent?.trim() === 'Mover')!.click();

    expect(move).toHaveBeenCalledWith(null);
  });

  // FR-061 / Session 2026-09-19 clarification: read-only wizard/table-board — details and Close
  // stay available, but the "Mover a" reassignment control is hidden.
  describe('readOnly', () => {
    const judge: JudgeDetailContent = {
      kind: 'judge',
      id: 'j1',
      displayName: 'Ada Lovelace',
      email: 'ada@example.com',
      allergies: null,
    };

    function createReadOnlyComponent() {
      const fixture = TestBed.createComponent(TableDetailModalComponent);
      fixture.componentRef.setInput('content', judge);
      fixture.componentRef.setInput('assignedTableIds', ['t1']);
      fixture.componentRef.setInput('tables', tables);
      fixture.componentRef.setInput('readOnly', true);
      fixture.detectChanges();
      return fixture;
    }

    it('hides the "Mover a" control and the Move button', () => {
      const fixture = createReadOnlyComponent();

      expect(fixture.nativeElement.querySelector('select')).toBeNull();
      const buttons = [...fixture.nativeElement.querySelectorAll('button')].map(
        (button: HTMLButtonElement) => button.textContent?.trim(),
      );
      expect(buttons).not.toContain('Mover');
    });

    it('still shows the details and the Close button, which still closes the modal', () => {
      const fixture = createReadOnlyComponent();

      expect(fixture.nativeElement.textContent).toContain('Ada Lovelace');
      expect(fixture.nativeElement.textContent).toContain('Mesa 1');

      const closed = jest.fn();
      fixture.componentInstance.closed.subscribe(closed);
      const buttons = [...fixture.nativeElement.querySelectorAll('button')] as HTMLButtonElement[];
      buttons.find((b) => b.textContent?.trim() === 'Cerrar')!.click();

      expect(closed).toHaveBeenCalledTimes(1);
    });
  });

  it('keeps the "Mover a" control visible when readOnly is false (default)', () => {
    const judge: JudgeDetailContent = {
      kind: 'judge',
      id: 'j1',
      displayName: 'Ada',
      allergies: null,
      email: 'a@example.com',
    };
    const fixture = createComponent(judge, []);

    expect(fixture.nativeElement.querySelector('select')).not.toBeNull();
    const buttons = [...fixture.nativeElement.querySelectorAll('button')].map(
      (button: HTMLButtonElement) => button.textContent?.trim(),
    );
    expect(buttons).toContain('Mover');
  });
});
