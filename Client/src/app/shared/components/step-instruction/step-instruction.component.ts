import { Component, computed, input, output } from '@angular/core';
import { MatTooltipModule } from '@angular/material/tooltip';
import { UnitSystem } from '../../../core/models/recipe.models';
import {
  InstructionIngredient,
  InstructionStep,
  buildInstructionSegments,
} from '../../../core/utils/step-instruction';

@Component({
  selector: 'app-step-instruction',
  imports: [MatTooltipModule],
  templateUrl: './step-instruction.component.html',
  styleUrl: './step-instruction.component.scss',
})
export class StepInstructionComponent {
  readonly step = input.required<InstructionStep>();
  readonly ingredients = input<readonly InstructionIngredient[]>([]);
  readonly factor = input<number>(1);
  readonly unitSystem = input<UnitSystem>('Original');
  readonly highlightedIngredientId = input<string | null>(null);
  readonly interactiveTimers = input<boolean>(false);

  readonly ingredientHover = output<string | null>();
  readonly ingredientSelect = output<string>();
  readonly timerSelect = output<{ label: string; durationSeconds: number }>();

  protected readonly segments = computed(() =>
    buildInstructionSegments(this.step(), this.ingredients(), this.factor(), this.unitSystem()),
  );

  protected onIngredientClick(event: MouseEvent, id: string | null | undefined): void {
    if (!id) return;
    event.stopPropagation();
    this.ingredientSelect.emit(id);
  }

  protected onIngredientKeydown(event: Event, id: string | null | undefined): void {
    if (!id) return;
    event.preventDefault();
    event.stopPropagation();
    this.ingredientSelect.emit(id);
  }

  protected onTimerClick(
    event: MouseEvent,
    durationSeconds: number | undefined,
    label: string | null | undefined,
  ): void {
    if (!durationSeconds || durationSeconds <= 0) return;
    event.stopPropagation();
    this.timerSelect.emit({ label: label?.trim() || 'Step Timer', durationSeconds });
  }

  protected onTimerKeydown(
    event: Event,
    durationSeconds: number | undefined,
    label: string | null | undefined,
  ): void {
    if (!durationSeconds || durationSeconds <= 0) return;
    event.preventDefault();
    event.stopPropagation();
    this.timerSelect.emit({ label: label?.trim() || 'Step Timer', durationSeconds });
  }
}
