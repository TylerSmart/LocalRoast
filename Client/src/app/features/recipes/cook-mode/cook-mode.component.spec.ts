import { ComponentFixture, TestBed } from '@angular/core/testing';
import { WritableSignal, signal } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { ActivatedRoute, Router, convertToParamMap } from '@angular/router';
import { of } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { RecipeDetailDto } from '../../../core/models/recipe.models';
import { KitchenTimerService } from '../../../core/services/kitchen-timer/kitchen-timer.service';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import { WakeLockService } from '../../../core/services/wake-lock/wake-lock.service';
import { SpeechNarrationService } from '../../../core/services/speech-narration/speech-narration.service';
import {
  VoiceCommandEvent,
  VoiceControlService,
} from '../../../core/services/voice-control/voice-control.service';
import { Subject } from 'rxjs';
import { AiKitchenHelperService } from '../../../core/services/ai-helpers/ai-kitchen-helper.service';
import { IngredientSubstitutionDialogComponent } from '../ingredient-substitution-dialog/ingredient-substitution-dialog.component';
import { KitchenQuestionDialogComponent } from '../kitchen-question-dialog/kitchen-question-dialog.component';
import { CookModeComponent } from './cook-mode.component';

describe('CookModeComponent', () => {
  let component: CookModeComponent;
  let fixture: ComponentFixture<CookModeComponent>;

  let mockRecipeService: {
    getRecipeById: ReturnType<typeof vi.fn>;
  };
  let mockWakeLockService: {
    acquire: ReturnType<typeof vi.fn>;
    release: ReturnType<typeof vi.fn>;
    status: ReturnType<typeof vi.fn>;
  };
  let mockKitchenTimerService: {
    startTimer: ReturnType<typeof vi.fn>;
    pauseTimer: ReturnType<typeof vi.fn>;
    resumeTimer: ReturnType<typeof vi.fn>;
    restartTimer: ReturnType<typeof vi.fn>;
    cancelTimer: ReturnType<typeof vi.fn>;
    addSeconds: ReturnType<typeof vi.fn>;
    resetTimer: ReturnType<typeof vi.fn>;
    dismissTimer: ReturnType<typeof vi.fn>;
    timers: ReturnType<typeof vi.fn>;
    notificationPermission: WritableSignal<NotificationPermission | 'unsupported'>;
    requestNotificationPermission: ReturnType<typeof vi.fn>;
  };
  let mockDialog: {
    open: ReturnType<typeof vi.fn>;
    openDialogs: object[];
  };
  let mockRouter: {
    navigate: ReturnType<typeof vi.fn>;
  };
  let isNarrationEnabledSignal: WritableSignal<boolean>;
  let isSpeakingSignal: WritableSignal<boolean>;
  let mockSpeechNarrationService: {
    isSupported: ReturnType<typeof vi.fn>;
    isEnabled: () => boolean;
    isSpeaking: () => boolean;
    toggleNarration: ReturnType<typeof vi.fn>;
    setEnabled: (val: boolean) => void;
    speakStep: ReturnType<typeof vi.fn>;
    speakText: ReturnType<typeof vi.fn>;
    stop: ReturnType<typeof vi.fn>;
  };
  let isVoiceListeningSignal: WritableSignal<boolean>;
  let commandSubject: Subject<VoiceCommandEvent>;
  let mockVoiceControlService: {
    isSupported: ReturnType<typeof vi.fn>;
    isListening: () => boolean;
    isEnabled: () => boolean;
    lastFeedback: ReturnType<typeof vi.fn>;
    errorMessage: ReturnType<typeof vi.fn>;
    toggleListening: ReturnType<typeof vi.fn>;
    startListening: ReturnType<typeof vi.fn>;
    stopListening: ReturnType<typeof vi.fn>;
    setFeedback: ReturnType<typeof vi.fn>;
    command$: Subject<VoiceCommandEvent>;
  };

  const mockRecipe: RecipeDetailDto = {
    id: 'rec-1',
    title: 'Beef Chili',
    slug: 'beef-chili',
    description: 'Hearty chili',
    status: 'Published',
    baseServings: 4,
    yieldDisplay: '4 bowls',
    prepTimeMinutes: 15,
    cookTimeMinutes: 45,
    totalTimeMinutes: 60,
    difficulty: 'Easy',
    sourceUrl: null,
    sourceName: null,
    sourceAuthor: null,
    sourceBookTitle: null,
    sourceBookPage: null,
    coverImagePath: null,
    thumbnailImagePath: null,
    timesCooked: 2,
    lastCookedAt: '2026-10-15T12:00:00Z',
    averageRating: 4.5,
    ratingCount: 2,
    cookLogs: [
      {
        id: 'cl-1',
        recipeId: 'rec-1',
        cookedByUserId: 'u1',
        cookedByDisplayName: 'Tyler',
        cookedAt: '2026-10-15T12:00:00Z',
        servingsMade: 4,
        rating: 5,
        notes: 'Added extra cumin, loved it!',
        photoImagePath: null,
        photoThumbnailPath: null,
        createdAt: '2026-10-15T12:00:00Z',
        modifiedAt: '2026-10-15T12:00:00Z',
      },
    ],
    ingredients: [
      {
        id: 'ing-1',
        sortOrder: 1,
        sectionName: 'Meat',
        quantity: 2,
        maxQuantity: null,
        unit: 'Lb',
        customUnitName: null,
        foodItemId: null,
        foodItemName: null,
        isPantryStaple: false,
        linkedRecipeId: null,
        linkedRecipeTitle: null,
        linkedRecipeSlug: null,
        displayName: 'Ground Beef',
        preparationNote: null,
        isOptional: false,
        originalRawText: null,
      },
      {
        id: 'ing-2',
        sortOrder: 2,
        sectionName: 'Seasoning',
        quantity: 2,
        maxQuantity: null,
        unit: 'Tbsp',
        customUnitName: null,
        foodItemId: null,
        foodItemName: null,
        isPantryStaple: true,
        linkedRecipeId: null,
        linkedRecipeTitle: null,
        linkedRecipeSlug: null,
        displayName: 'Chili Powder',
        preparationNote: null,
        isOptional: false,
        originalRawText: null,
      },
    ],
    steps: [
      {
        id: 'st-1',
        stepNumber: 1,
        sectionName: 'Brown Meat',
        instruction: 'Brown ground beef in a large pot over medium heat.',
        imagePath: null,
        timers: [{ id: 't-1', sortOrder: 1, durationSeconds: 600, label: 'Brown Beef' }],
      },
      {
        id: 'st-2',
        stepNumber: 2,
        sectionName: 'Simmer',
        instruction: 'Stir in chili powder and simmer gently.',
        imagePath: null,
        timers: [{ id: 't-2', sortOrder: 1, durationSeconds: 1800, label: 'Simmer Chili' }],
      },
    ],
    linkedSubRecipes: [],
    collections: [],
    tags: [],
    createdAt: '2026-01-01T00:00:00Z',
    createdBy: 'system',
    modifiedAt: '2026-01-01T00:00:00Z',
    modifiedBy: 'system',
  };

  it('renders scaled inline amount chips without step callouts and narrates the scaled text', () => {
    const ingredient = { ...mockRecipe.ingredients[0], quantity: 2, unit: 'Cup' as const };
    const step = {
      ...mockRecipe.steps[0],
      instruction:
        'Whisk ||{"ingredient":"Ground Beef","amount":1,"unit":"cup"}|| in, then reduce to 1 cup.',
    };
    component['recipe'].set({ ...mockRecipe, ingredients: [ingredient], steps: [step] });
    component['activeStepIndex'].set(0);
    component['targetServings'].set(mockRecipe.baseServings * 2);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('.instruction-text')?.textContent?.trim()).toBe(
      'Whisk 2 cups Ground Beef in, then reduce to 1 cup.',
    );
    expect(el.querySelector('.inline-amount')?.textContent).toBe('2 cups Ground Beef');
    expect(el.querySelector('.step-callouts-box')).toBeNull();
    component['narrateCurrentStep']();
    expect(mockSpeechNarrationService.speakStep).toHaveBeenLastCalledWith(
      step.stepNumber,
      'Whisk 2 cups Ground Beef in, then reduce to 1 cup.',
      step.sectionName,
    );
  });

  it('uses scaled inline tokens with authored equivalent and speaks instruction directly', () => {
    const ingredient = {
      ...mockRecipe.ingredients[0],
      quantity: 5,
      unit: 'Cup' as const,
      alternativeMeasurement: { quantity: 25, unit: 'Oz' as const },
      preferAlternativeMeasurement: true,
    };
    const step = {
      ...mockRecipe.steps[0],
      instruction: 'Mix ||{"ingredient":"Ground Beef","amount":1,"unit":"cup"}|| in bowl.',
    };
    component['recipe'].set({ ...mockRecipe, ingredients: [ingredient], steps: [step] });
    component['targetServings'].set(mockRecipe.baseServings);
    component['targetSystem'].set('Metric');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.inline-amount')?.textContent).toBe(
      `142 g ${ingredient.displayName}`,
    );
    component['narrateCurrentStep']();
    expect(mockSpeechNarrationService.speakStep).toHaveBeenCalledWith(
      step.stepNumber,
      `Mix 142 g ${ingredient.displayName} in bowl.`,
      step.sectionName,
    );
    component.toggleIngredientMeasurement(ingredient);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.inline-amount')?.textContent).toBe(
      `237 ml ${ingredient.displayName}`,
    );
    component.toggleIngredientMeasurement(ingredient);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.inline-amount')?.textContent).toBe(
      `142 g ${ingredient.displayName}`,
    );
  });

  beforeEach(async () => {
    mockRecipeService = {
      getRecipeById: vi.fn().mockReturnValue(of(mockRecipe)),
    };
    mockWakeLockService = {
      acquire: vi.fn().mockResolvedValue(undefined),
      release: vi.fn().mockResolvedValue(undefined),
      status: vi.fn().mockReturnValue('active'),
    };
    mockKitchenTimerService = {
      startTimer: vi.fn().mockReturnValue('t-123'),
      pauseTimer: vi.fn(),
      resumeTimer: vi.fn(),
      restartTimer: vi.fn(),
      cancelTimer: vi.fn(),
      addSeconds: vi.fn(),
      resetTimer: vi.fn(),
      dismissTimer: vi.fn(),
      timers: vi.fn().mockReturnValue([]),
      notificationPermission: signal<NotificationPermission | 'unsupported'>('default'),
      requestNotificationPermission: vi.fn().mockResolvedValue('granted'),
    };
    mockDialog = {
      open: vi.fn().mockReturnValue({ afterClosed: () => of(null) }),
      openDialogs: [],
    };
    mockRouter = {
      navigate: vi.fn().mockResolvedValue(true),
    };
    isNarrationEnabledSignal = signal(false);
    isSpeakingSignal = signal(false);
    mockSpeechNarrationService = {
      isSupported: vi.fn().mockReturnValue(true),
      isEnabled: () => isNarrationEnabledSignal(),
      isSpeaking: () => isSpeakingSignal(),
      toggleNarration: vi.fn(() => {
        isNarrationEnabledSignal.update((v) => !v);
        return isNarrationEnabledSignal();
      }),
      setEnabled: (val: boolean) => isNarrationEnabledSignal.set(val),
      speakStep: vi.fn(),
      speakText: vi.fn(),
      stop: vi.fn(),
    };
    isVoiceListeningSignal = signal(false);
    commandSubject = new Subject<VoiceCommandEvent>();
    mockVoiceControlService = {
      isSupported: vi.fn().mockReturnValue(true),
      isListening: () => isVoiceListeningSignal(),
      isEnabled: () => isVoiceListeningSignal(),
      lastFeedback: vi.fn().mockReturnValue(null),
      errorMessage: vi.fn().mockReturnValue(null),
      toggleListening: vi.fn(() => {
        isVoiceListeningSignal.update((v) => !v);
        return isVoiceListeningSignal();
      }),
      startListening: vi.fn(() => {
        isVoiceListeningSignal.set(true);
        return true;
      }),
      stopListening: vi.fn(() => isVoiceListeningSignal.set(false)),
      setFeedback: vi.fn(),
      command$: commandSubject,
    };
    const mockAiHelperService = {
      checkStatus: vi
        .fn()
        .mockReturnValue(of({ isAvailable: true, provider: 'Ollama', latencyMs: 25 })),
      status: signal({ isAvailable: true, provider: 'Ollama', latencyMs: 25 }),
      isAvailable: signal(true),
    };

    await TestBed.configureTestingModule({
      imports: [CookModeComponent],
      providers: [
        { provide: RecipeService, useValue: mockRecipeService },
        { provide: WakeLockService, useValue: mockWakeLockService },
        { provide: KitchenTimerService, useValue: mockKitchenTimerService },
        { provide: SpeechNarrationService, useValue: mockSpeechNarrationService },
        { provide: VoiceControlService, useValue: mockVoiceControlService },
        { provide: MatDialog, useValue: mockDialog },
        { provide: Router, useValue: mockRouter },
        { provide: AiKitchenHelperService, useValue: mockAiHelperService },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: { get: () => 'rec-1' },
              queryParamMap: {
                has: (k: string) => k === 'servings',
                get: (k: string) => (k === 'servings' ? '8' : null),
              },
            },
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(CookModeComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads recipe, acquires wake lock, and applies servings query param', () => {
    expect(mockRecipeService.getRecipeById).toHaveBeenCalledWith('rec-1');
    expect(mockWakeLockService.acquire).toHaveBeenCalled();
    expect(component['recipe']()?.title).toBe('Beef Chili');
    expect(component['targetServings']()).toBe(8);
    expect(component['scaleFactor']()).toBe(2);
  });

  it('opens ingredient and step explanations without checking the ingredient', () => {
    const ingredientButton: HTMLButtonElement =
      fixture.nativeElement.querySelector('.desktop-explain-btn');
    ingredientButton.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    ingredientButton.click();
    expect(component['checkedIngredients']()['ing-1']).toBeUndefined();
    expect(mockDialog.open).toHaveBeenLastCalledWith(
      KitchenQuestionDialogComponent,
      expect.objectContaining({
        data: expect.objectContaining({
          recipeId: 'rec-1',
          recipeIngredientId: 'ing-1',
          ingredientName: 'Ground Beef',
        }),
      }),
    );

    const stepButton: HTMLButtonElement =
      fixture.nativeElement.querySelector('.step-ai-explain-btn');
    stepButton.click();
    expect(mockDialog.open).toHaveBeenLastCalledWith(
      KitchenQuestionDialogComponent,
      expect.objectContaining({
        data: expect.objectContaining({ recipeId: 'rec-1', recipeStepId: 'st-1', stepNumber: 1 }),
      }),
    );
  });

  it('does not navigate cook steps with arrow keys while Kitchen AI is open', () => {
    const closed = new Subject<void>();
    mockDialog.open.mockReturnValueOnce({ afterClosed: () => closed.asObservable() });
    component.openKitchenQuestion();
    component['onWindowKeydown'](new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    expect(component['activeStepIndex']()).toBe(0);

    closed.next();
    component['onWindowKeydown'](new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    expect(component['activeStepIndex']()).toBe(1);
  });

  it('navigates through steps using nextStep and prevStep', () => {
    expect(component['activeStepIndex']()).toBe(0);

    component['nextStep']();
    expect(component['activeStepIndex']()).toBe(1);

    component['prevStep']();
    expect(component['activeStepIndex']()).toBe(0);
  });

  it('responds to keyboard ArrowRight and ArrowLeft', () => {
    component['onWindowKeydown'](new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    expect(component['activeStepIndex']()).toBe(1);

    component['onWindowKeydown'](new KeyboardEvent('keydown', { key: 'ArrowLeft' }));
    expect(component['activeStepIndex']()).toBe(0);
  });

  it('keeps step shortcuts behind dialogs and dismisses the ingredients drawer with Escape', () => {
    mockDialog.openDialogs = [{}];
    component['onWindowKeydown'](new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    expect(component['activeStepIndex']()).toBe(0);
    mockDialog.openDialogs = [];

    component['isMobileDrawerOpen'].set(true);
    component['onWindowKeydown'](new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    expect(component['activeStepIndex']()).toBe(0);
    component['onWindowKeydown'](new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(component['isMobileDrawerOpen']()).toBe(false);
  });

  it('launches a step timer via KitchenTimerService', () => {
    const timer = mockRecipe.steps[0].timers[0];
    component['startStepTimer'](timer, 1);

    expect(mockKitchenTimerService.startTimer).toHaveBeenCalledWith(
      'rec-1',
      'Beef Chili',
      'Brown Beef',
      600,
      1,
    );
  });

  it('opens CookLogDialog when clicking Finish & Log Cook on last step', () => {
    component['goToStep'](1);
    component['nextStep']();

    expect(mockDialog.open).toHaveBeenCalled();
  });

  it('releases wake lock on component destroy', () => {
    fixture.destroy();
    expect(mockWakeLockService.release).toHaveBeenCalled();
  });

  it('opens ingredient substitution dialog when requested', () => {
    const item = component['groupedIngredients']()[0].items[0];
    const event = new MouseEvent('click');
    const stopSpy = vi.spyOn(event, 'stopPropagation');

    component.openIngredientSubstitution(item, event);

    expect(stopSpy).toHaveBeenCalled();
    expect(mockDialog.open).toHaveBeenCalledWith(IngredientSubstitutionDialogComponent, {
      data: expect.objectContaining({
        recipeTitle: 'Beef Chili',
        ingredientDisplayName: item.ingredient.displayName,
      }),
      width: '540px',
      maxWidth: '95vw',
    });
  });

  it('toggles voice narration and speaks current step when enabled', () => {
    expect(mockSpeechNarrationService.isEnabled()).toBe(false);

    component['toggleNarration']();

    expect(mockSpeechNarrationService.toggleNarration).toHaveBeenCalled();
    expect(mockSpeechNarrationService.speakStep).toHaveBeenCalledWith(
      1,
      'Brown ground beef in a large pot over medium heat.',
      'Brown Meat',
    );
  });

  it('automatically narrates subsequent steps when moving next/prev if narration is enabled', () => {
    mockSpeechNarrationService.setEnabled(true);
    mockSpeechNarrationService.speakStep.mockClear();

    component['nextStep']();
    expect(component['activeStepIndex']()).toBe(1);
    expect(mockSpeechNarrationService.speakStep).toHaveBeenCalledWith(
      2,
      'Stir in chili powder and simmer gently.',
      'Simmer',
    );

    mockSpeechNarrationService.speakStep.mockClear();
    component['prevStep']();
    expect(component['activeStepIndex']()).toBe(0);
    expect(mockSpeechNarrationService.speakStep).toHaveBeenCalledWith(
      1,
      'Brown ground beef in a large pot over medium heat.',
      'Brown Meat',
    );
  });

  it('toggles manual step audio on the step card', () => {
    component['toggleStepAudioManual']();
    expect(mockSpeechNarrationService.speakStep).toHaveBeenCalledWith(
      1,
      'Brown ground beef in a large pot over medium heat.',
      'Brown Meat',
    );

    // If currently speaking, clicking manual audio button stops it
    isSpeakingSignal.set(true);
    component['toggleStepAudioManual']();
    expect(mockSpeechNarrationService.stop).toHaveBeenCalled();
  });

  it('stops speech narration when exiting cook mode or destroying component', () => {
    component['exitCookMode']();
    expect(mockSpeechNarrationService.stop).toHaveBeenCalled();

    mockSpeechNarrationService.stop.mockClear();
    fixture.destroy();
    expect(mockSpeechNarrationService.stop).toHaveBeenCalled();
  });

  it('toggles voice control listening via toggleVoiceControl()', () => {
    expect(mockVoiceControlService.isListening()).toBe(false);

    component['toggleVoiceControl']();
    expect(mockVoiceControlService.toggleListening).toHaveBeenCalled();
    expect(mockVoiceControlService.isListening()).toBe(true);
  });

  it('handles "next" voice command by advancing step', () => {
    expect(component['activeStepIndex']()).toBe(0);

    commandSubject.next({ action: 'next', transcript: 'next step', matchedKeyword: 'next' });
    expect(component['activeStepIndex']()).toBe(1);
  });

  it('handles "previous" voice command by returning to previous step', () => {
    component['goToStep'](1);
    expect(component['activeStepIndex']()).toBe(1);

    commandSubject.next({ action: 'previous', transcript: 'go back', matchedKeyword: 'previous' });
    expect(component['activeStepIndex']()).toBe(0);
  });

  it('handles "repeat" voice command by speaking the active step', () => {
    mockSpeechNarrationService.speakStep.mockClear();

    commandSubject.next({
      action: 'repeat',
      transcript: 'repeat please',
      matchedKeyword: 'repeat',
    });

    expect(mockSpeechNarrationService.speakStep).toHaveBeenCalledWith(
      1,
      'Brown ground beef in a large pot over medium heat.',
      'Brown Meat',
    );
  });

  it('handles "check" voice command by toggling active step checked', () => {
    const stepId = mockRecipe.steps[0].id;
    expect(component['checkedSteps']()[stepId]).toBeFalsy();

    commandSubject.next({ action: 'check', transcript: 'done', matchedKeyword: 'check' });
    expect(component['checkedSteps']()[stepId]).toBe(true);
  });

  it('handles "timer" voice command by starting active step timer', () => {
    commandSubject.next({ action: 'timer', transcript: 'start timer', matchedKeyword: 'timer' });

    expect(mockKitchenTimerService.startTimer).toHaveBeenCalledWith(
      'rec-1',
      'Beef Chili',
      'Brown Beef',
      600,
      1,
    );
    expect(mockVoiceControlService.setFeedback).toHaveBeenCalledWith(
      'Started timer: Brown Beef · 10 min',
    );
  });

  it('selects the unstarted timer when multiple timers exist on the active step', () => {
    // Inject second timer into step 1
    const current = component['recipe']()!;
    current.steps[0].timers.push({
      id: 'st-2',
      sortOrder: 2,
      durationSeconds: 1200,
      label: 'Brown Beef',
    });

    // Timer 1 is already running in kitchenTimerService
    mockKitchenTimerService.timers.mockReturnValue([
      {
        id: 'timer-1',
        recipeId: 'rec-1',
        recipeTitle: 'Beef Chili',
        stepNumber: 1,
        label: 'Brown Beef',
        totalDurationSeconds: 600,
        remainingSeconds: 300,
        endsAtMs: 123456,
        state: 'running',
      },
    ]);

    commandSubject.next({ action: 'timer', transcript: 'start timer', matchedKeyword: 'timer' });

    // It should have chosen the unstarted second timer (1200s)
    expect(mockKitchenTimerService.startTimer).toHaveBeenCalledWith(
      'rec-1',
      'Beef Chili',
      'Brown Beef',
      1200,
      1,
    );
    expect(mockVoiceControlService.setFeedback).toHaveBeenCalledWith(
      'Started timer: Brown Beef · 20 min (2 of 2)',
    );
  });

  it('handles "pause_timer" voice command by pausing active timer', () => {
    mockKitchenTimerService.timers.mockReturnValue([
      {
        id: 'timer-1',
        recipeId: 'rec-1',
        recipeTitle: 'Beef Chili',
        stepNumber: 1,
        label: 'Brown Beef',
        totalDurationSeconds: 600,
        remainingSeconds: 400,
        endsAtMs: 123456,
        state: 'running',
      },
    ]);

    commandSubject.next({
      action: 'pause_timer',
      transcript: 'pause timer',
      matchedKeyword: 'pause timer',
    });

    expect(mockKitchenTimerService.pauseTimer).toHaveBeenCalledWith('timer-1');
    expect(mockVoiceControlService.setFeedback).toHaveBeenCalledWith('Paused timer: Brown Beef');
  });

  it('handles "resume_timer" voice command by resuming paused timer', () => {
    mockKitchenTimerService.timers.mockReturnValue([
      {
        id: 'timer-1',
        recipeId: 'rec-1',
        recipeTitle: 'Beef Chili',
        stepNumber: 1,
        label: 'Brown Beef',
        totalDurationSeconds: 600,
        remainingSeconds: 400,
        endsAtMs: null,
        state: 'paused',
      },
    ]);

    commandSubject.next({
      action: 'resume_timer',
      transcript: 'resume timer',
      matchedKeyword: 'resume timer',
    });

    expect(mockKitchenTimerService.resumeTimer).toHaveBeenCalledWith('timer-1');
    expect(mockVoiceControlService.setFeedback).toHaveBeenCalledWith('Resumed timer: Brown Beef');
  });

  it('handles "restart_timer" voice command by restarting timer', () => {
    mockKitchenTimerService.timers.mockReturnValue([
      {
        id: 'timer-1',
        recipeId: 'rec-1',
        recipeTitle: 'Beef Chili',
        stepNumber: 1,
        label: 'Brown Beef',
        totalDurationSeconds: 600,
        remainingSeconds: 100,
        endsAtMs: 123456,
        state: 'running',
      },
    ]);

    commandSubject.next({
      action: 'restart_timer',
      transcript: 'restart timer',
      matchedKeyword: 'restart timer',
    });

    expect(mockKitchenTimerService.restartTimer).toHaveBeenCalledWith('timer-1');
    expect(mockVoiceControlService.setFeedback).toHaveBeenCalledWith('Restarted timer: Brown Beef');
  });

  it('handles "cancel_timer" voice command by cancelling timer', () => {
    mockKitchenTimerService.timers.mockReturnValue([
      {
        id: 'timer-1',
        recipeId: 'rec-1',
        recipeTitle: 'Beef Chili',
        stepNumber: 1,
        label: 'Brown Beef',
        totalDurationSeconds: 600,
        remainingSeconds: 400,
        endsAtMs: 123456,
        state: 'running',
      },
    ]);

    commandSubject.next({
      action: 'cancel_timer',
      transcript: 'cancel timer',
      matchedKeyword: 'cancel timer',
    });

    expect(mockKitchenTimerService.cancelTimer).toHaveBeenCalledWith('timer-1');
    expect(mockVoiceControlService.setFeedback).toHaveBeenCalledWith('Cancelled timer: Brown Beef');
  });

  it('provides friendly feedback when timer commands find no matching timer', () => {
    mockKitchenTimerService.timers.mockReturnValue([]);

    commandSubject.next({
      action: 'pause_timer',
      transcript: 'pause timer',
      matchedKeyword: 'pause timer',
    });
    expect(mockVoiceControlService.setFeedback).toHaveBeenCalledWith(
      'No running timer to pause',
      2500,
    );

    // Reset lastVoiceCommandTime on component to allow next command through debounce
    (component as unknown as { lastVoiceCommandTime: number }).lastVoiceCommandTime = 0;

    commandSubject.next({
      action: 'resume_timer',
      transcript: 'resume timer',
      matchedKeyword: 'resume timer',
    });
    expect(mockVoiceControlService.setFeedback).toHaveBeenCalledWith(
      'No paused timer to resume',
      2500,
    );
  });

  it('handles "help" voice command by toggling help cheatsheet', () => {
    expect(component['showVoiceHelp']()).toBe(false);

    commandSubject.next({ action: 'help', transcript: 'help', matchedKeyword: 'help' });
    expect(component['showVoiceHelp']()).toBe(true);
  });

  it('debounces rapid voice command actions in component', () => {
    expect(component['activeStepIndex']()).toBe(0);

    commandSubject.next({ action: 'next', transcript: 'next', matchedKeyword: 'next' });
    expect(component['activeStepIndex']()).toBe(1);

    // Rapid duplicate event within 800ms debounce window
    commandSubject.next({ action: 'next', transcript: 'next', matchedKeyword: 'next' });
    // Still at step 1 because second event was ignored by debounce
    expect(component['activeStepIndex']()).toBe(1);
  });

  it('stops voice listening and cleans up subscription on component destroy or exit', () => {
    component['exitCookMode']();
    expect(mockVoiceControlService.stopListening).toHaveBeenCalled();

    mockVoiceControlService.stopListening.mockClear();
    fixture.destroy();
    expect(mockVoiceControlService.stopListening).toHaveBeenCalled();
  });

  it('syncs active step, completed steps, checked ingredients, servings, and units to query params', () => {
    mockRouter.navigate.mockClear();

    component['toggleIngredient']('ing-1');
    expect(mockRouter.navigate).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: expect.objectContaining({ ing: '1', steps: null, step: null }),
        replaceUrl: true,
        scroll: 'manual',
      }),
    );

    component['toggleStepChecked']('st-1');
    expect(mockRouter.navigate).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: expect.objectContaining({ ing: '1', steps: '1', step: null }),
        replaceUrl: true,
      }),
    );

    component['nextStep']();
    expect(mockRouter.navigate).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: expect.objectContaining({ ing: '1', steps: '1', step: 2 }),
        replaceUrl: true,
      }),
    );
  });

  it('restores active step, completed steps, checked ingredients, servings, and units from query params', () => {
    const activatedRoute = TestBed.inject(ActivatedRoute);
    const snapshot = activatedRoute.snapshot as unknown as {
      queryParamMap: ReturnType<typeof convertToParamMap>;
    };
    snapshot.queryParamMap = convertToParamMap({
      servings: '6',
      units: 'Metric',
      step: '2',
      ing: '1',
      steps: '1',
    });

    component.ngOnInit();
    expect(component['targetServings']()).toBe(6);
    expect(component['targetSystem']()).toBe('Metric');
    expect(component['activeStepIndex']()).toBe(1);
    expect(component['checkedIngredients']()['ing-1']).toBe(true);
    expect(component['checkedSteps']()['st-1']).toBe(true);
  });

  it('shows Enable Alerts button when notificationPermission is default and requests permission on click', () => {
    fixture.detectChanges();
    const btn: HTMLButtonElement | null = fixture.nativeElement.querySelector(
      '[data-testid="enable-timer-notifications-btn"]',
    );
    expect(btn).not.toBeNull();
    btn?.click();
    expect(mockKitchenTimerService.requestNotificationPermission).toHaveBeenCalled();

    mockKitchenTimerService.notificationPermission.set('granted');
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('[data-testid="enable-timer-notifications-btn"]'),
    ).toBeNull();
  });

  it('supports multi-dish query params and switching tabs while preserving dish state', () => {
    const secondRecipe: RecipeDetailDto = {
      ...mockRecipe,
      id: 'rec-2',
      title: 'Garlic Bread',
      slug: 'garlic-bread',
      baseServings: 4,
      steps: [
        {
          id: 'gb-1',
          stepNumber: 1,
          sectionName: null,
          instruction: 'Slice bread and butter.',
          imagePath: null,
          timers: [],
        },
      ],
    };

    mockRecipeService.getRecipeById.mockImplementation((id: string) =>
      of(id === 'rec-2' ? secondRecipe : mockRecipe),
    );

    const activatedRoute = TestBed.inject(ActivatedRoute);
    const snapshot = activatedRoute.snapshot as unknown as {
      queryParamMap: ReturnType<typeof convertToParamMap>;
    };
    snapshot.queryParamMap = convertToParamMap({
      dishes: 'rec-1,rec-2',
      servingsMap: 'rec-1:6,rec-2:2',
    });

    component.ngOnInit();
    fixture.detectChanges();

    expect(component['dishSessions']().length).toBe(2);
    expect(component['targetServings']()).toBe(6);

    component['goToStep'](1);
    component['switchDish']('rec-2');
    fixture.detectChanges();

    expect(component['recipe']()?.id).toBe('rec-2');
    expect(component['targetServings']()).toBe(2);

    component['switchDish']('rec-1');
    fixture.detectChanges();
    expect(component['activeStepIndex']()).toBe(1);
    expect(component['targetServings']()).toBe(6);
  });

  it('renders scaled sub-recipe steps and Step 0 Mise en Place view', () => {
    const withSubAndPreheat: RecipeDetailDto = {
      ...mockRecipe,
      tags: [{ id: 'tag-eq', name: 'Dutch Oven', slug: 'dutch-oven', category: 'Equipment' }],
      ingredients: [
        {
          ...mockRecipe.ingredients[0],
          preparationNote: 'finely diced',
        },
        mockRecipe.ingredients[1],
      ],
      steps: [
        {
          id: 'st-preheat',
          stepNumber: 1,
          sectionName: 'Prep',
          instruction: 'Preheat oven to ||{"type":"temperature","fahrenheit":400}||.',
          imagePath: null,
          timers: [],
        },
        mockRecipe.steps[1],
      ],
      linkedSubRecipes: [
        {
          id: 'sub-1',
          title: 'Secret Spice Mix',
          slug: 'secret-spice-mix',
          baseServings: 4,
          yieldDisplay: null,
          ingredients: [
            {
              id: 'sub-i1',
              sortOrder: 1,
              sectionName: null,
              quantity: 1,
              maxQuantity: null,
              unit: 'Tbsp',
              customUnitName: null,
              foodItemId: null,
              foodItemName: null,
              isPantryStaple: false,
              linkedRecipeId: null,
              linkedRecipeTitle: null,
              linkedRecipeSlug: null,
              displayName: 'Smoked Paprika',
              preparationNote: null,
              isOptional: false,
              originalRawText: null,
            },
          ],
          steps: [
            {
              id: 'sub-s1',
              stepNumber: 1,
              sectionName: null,
              instruction:
                'Toast spices for ||{"type":"timer","seconds":120,"label":"Toast Spices"}||.',
              imagePath: null,
              timers: [],
            },
          ],
        },
      ],
    };

    component['recipe'].set(withSubAndPreheat);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Secret Spice Mix');
    expect(el.textContent).toContain('Toast spices for 2m (Toast Spices).');

    const prepBtn = el.querySelector('[data-testid="prep-step-btn"]') as HTMLButtonElement;
    expect(prepBtn).toBeTruthy();
    prepBtn.click();
    fixture.detectChanges();

    const prepCard = el.querySelector('[data-testid="cook-prep-card"]');
    expect(prepCard).toBeTruthy();
    expect(prepCard?.textContent).toContain('400°F');
    expect(prepCard?.textContent).toContain('Dutch Oven');
    expect(prepCard?.textContent).toContain('finely diced');

    const beginBtn = el.querySelector('[data-testid="begin-step-one-btn"]') as HTMLButtonElement;
    beginBtn.click();
    fixture.detectChanges();
    expect(component['showPrepView']()).toBe(false);
    expect(component['activeStepIndex']()).toBe(0);
  });

  it('handles touch swipe left/right and new voice commands (show_ingredients, read_ingredients, custom_timer)', () => {
    component['onStepCardPointerDown']({
      pointerType: 'touch',
      clientX: 250,
      clientY: 200,
      pointerId: 1,
      target: document.createElement('div'),
    } as unknown as PointerEvent);
    component['onStepCardPointerUp']({
      pointerType: 'touch',
      clientX: 120,
      clientY: 205,
      pointerId: 1,
    } as unknown as PointerEvent);
    expect(component['activeStepIndex']()).toBe(1);

    component['onStepCardPointerDown']({
      pointerType: 'touch',
      clientX: 100,
      clientY: 200,
      pointerId: 2,
      target: document.createElement('div'),
    } as unknown as PointerEvent);
    component['onStepCardPointerUp']({
      pointerType: 'touch',
      clientX: 220,
      clientY: 205,
      pointerId: 2,
    } as unknown as PointerEvent);
    expect(component['activeStepIndex']()).toBe(0);

    (component as unknown as { lastVoiceCommandTime: number }).lastVoiceCommandTime = 0;
    commandSubject.next({
      action: 'show_ingredients',
      transcript: 'show ingredients',
      matchedKeyword: 'ingredients',
    });
    expect(component['isMobileDrawerOpen']()).toBe(true);

    (component as unknown as { lastVoiceCommandTime: number }).lastVoiceCommandTime = 0;
    commandSubject.next({
      action: 'read_ingredients',
      transcript: 'read ingredients',
      matchedKeyword: 'read ingredients',
    });
    expect(mockSpeechNarrationService.speakText).toHaveBeenCalledWith(
      expect.stringContaining('Ground Beef'),
    );

    (component as unknown as { lastVoiceCommandTime: number }).lastVoiceCommandTime = 0;
    commandSubject.next({
      action: 'custom_timer',
      transcript: 'set a 5 minute timer',
      matchedKeyword: 'custom timer',
      durationSeconds: 300,
      timerLabel: 'Voice Timer',
    });
    expect(mockKitchenTimerService.startTimer).toHaveBeenCalledWith(
      'rec-1',
      'Beef Chili',
      'Voice Timer',
      300,
      null,
    );

    component['toggleMobileControls']();
    expect(component['isMobileControlsExpanded']()).toBe(true);
  });

  it('supports editable exact servings, reverse scaling, and forwards mealPlanEntryId to CookLogDialogComponent', () => {
    component['mealPlanEntryId'].set('mp-entry-7');
    component['beginEditServings']();
    component['servingsInputDraft'].set('0.25');
    component['commitEditServings']();
    expect(component['targetServings']()).toBe(0.25);

    component['toggleReverseScalePanel']();
    component['onReverseIngredientChanged']('ing-1');
    component['reverseScaleAvailableQty'].set(3);
    component['applyReverseScale']();
    expect(component['targetServings']()).toBe(6);

    mockDialog.open.mockReturnValue({ afterClosed: () => of(false) });
    component['openCookLogDialog']();
    expect(mockDialog.open).toHaveBeenCalledWith(
      expect.anything(),
      expect.objectContaining({
        data: expect.objectContaining({
          recipeId: 'rec-1',
          targetServings: 6,
          mealPlanEntryId: 'mp-entry-7',
        }),
      }),
    );
  });
});
