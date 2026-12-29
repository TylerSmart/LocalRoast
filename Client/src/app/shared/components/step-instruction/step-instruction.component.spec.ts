import { ComponentFixture, TestBed } from '@angular/core/testing';
import { InstructionIngredient, InstructionStep } from '../../../core/utils/step-instruction';
import { StepInstructionComponent } from './step-instruction.component';

describe('StepInstructionComponent', () => {
  let fixture: ComponentFixture<StepInstructionComponent>;

  const ingredients: InstructionIngredient[] = [
    { id: 'butter', displayName: 'butter', quantity: 1, unit: 'Cup' },
  ];
  const step: InstructionStep = {
    instruction: 'Melt ||{"ingredient":"butter","amount":1,"unit":"cup"}|| and bake at 350°F.',
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [StepInstructionComponent],
    }).compileComponents();
    fixture = TestBed.createComponent(StepInstructionComponent);
    fixture.componentRef.setInput('step', step);
    fixture.componentRef.setInput('ingredients', ingredients);
  });

  it('renders the verbatim text with a chip for ingredient amounts', () => {
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toBe('Melt 1 cup butter and bake at 350°F.');
    const chips = el.querySelectorAll('.inline-amount');
    expect(chips.length).toBe(1);
    expect(chips[0].textContent).toBe('1 cup butter');
    const describedBy = chips[0].getAttribute('aria-describedby');
    expect(describedBy).toBeTruthy();
    expect(document.getElementById(describedBy!)?.textContent?.trim()).toBe('butter');
    expect(chips[0].classList).not.toContain('is-scaled');
  });

  it('scales ingredient amounts but keeps plain text unchanged', () => {
    fixture.componentRef.setInput('factor', 2);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const chip = el.querySelector('.inline-amount')!;
    expect(chip.textContent).toContain('2 cups butter');
    expect(chip.classList).toContain('is-scaled');
    expect(el.textContent).toContain('350°F');
  });

  it('renders fixed timer tokens', () => {
    const timerStep: InstructionStep = {
      instruction: 'Simmer for ||{"type":"timer","seconds":300,"label":"Simmer"}||.',
    };
    fixture.componentRef.setInput('step', timerStep);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const fixedChip = el.querySelector('.fixed-amount');
    expect(fixedChip?.textContent).toBe('5m (Simmer)');
  });

  it('renders mixture, dimension, and fixed chips with expected scaling behavior', () => {
    const richStep: InstructionStep = {
      instruction:
        'Spread ||{"type":"mixture","name":"glaze","amount":2,"unit":"tbsp"}|| in a ||{"type":"dimension","value":9,"unit":"inch","hyphenated":true}|| pan with ||{"type":"fixed","amount":1,"unit":"tsp","name":"salt"}||.',
    };
    fixture.componentRef.setInput('step', richStep);
    fixture.componentRef.setInput('factor', 2);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('1/4 cup glaze');
    expect(el.textContent).toContain('9-inch');
    expect(el.textContent).toContain('1 tsp');
    expect(el.querySelectorAll('.inline-amount.is-scaled').length).toBe(1);
    expect(el.querySelectorAll('.fixed-amount').length).toBe(2);
  });

  it('highlights linked/sub-recipe/unquantified pills and emits hover & select events', () => {
    const eggs: InstructionIngredient = {
      id: 'ing-eggs',
      displayName: 'Easy-Peel Hard-Cooked Eggs',
      quantity: 6,
      linkedRecipeId: 'sub-eggs',
    };
    fixture.componentRef.setInput('ingredients', [eggs]);
    fixture.componentRef.setInput('step', {
      instruction: 'Peel ||{"type":"ingredient","ingredient":"eggs","ingredientIndex":0}||.',
    });
    fixture.componentRef.setInput('highlightedIngredientId', 'ing-eggs');
    fixture.detectChanges();

    const hovered: (string | null)[] = [];
    const selected: string[] = [];
    fixture.componentInstance.ingredientHover.subscribe((id) => hovered.push(id));
    fixture.componentInstance.ingredientSelect.subscribe((id) => selected.push(id));

    const chip = fixture.nativeElement.querySelector('.inline-amount.is-linked') as HTMLElement;
    expect(chip).toBeTruthy();
    expect(chip.classList).toContain('is-linked');
    expect(chip.classList).toContain('is-unquantified');
    expect(chip.classList).toContain('is-subrecipe');
    expect(chip.classList).toContain('is-highlighted');

    chip.dispatchEvent(new MouseEvent('mouseenter'));
    chip.dispatchEvent(new MouseEvent('click'));
    chip.dispatchEvent(new MouseEvent('mouseleave'));

    expect(hovered).toEqual(['ing-eggs', null]);
    expect(selected).toEqual(['ing-eggs']);
  });

  it('emits timerSelect when interactiveTimers is true and timer chip is clicked', () => {
    fixture.componentRef.setInput('step', {
      instruction: 'Simmer for ||{"type":"timer","seconds":420,"label":"Simmer Sauce"}||.',
    });
    fixture.componentRef.setInput('interactiveTimers', true);
    fixture.detectChanges();

    const selectedTimers: { label: string; durationSeconds: number }[] = [];
    fixture.componentInstance.timerSelect.subscribe((evt) => selectedTimers.push(evt));

    const timerChip = fixture.nativeElement.querySelector(
      '.fixed-amount.is-timer.is-interactive',
    ) as HTMLElement;
    expect(timerChip).toBeTruthy();
    timerChip.click();

    expect(selectedTimers).toEqual([{ label: 'Simmer Sauce', durationSeconds: 420 }]);
  });
});
