import { Service, signal } from '@angular/core';
import { Subject } from 'rxjs';
import { APP_STORAGE_PREFIX } from '../../../app.branding';

export const COOK_VOICE_STORAGE_KEY = `${APP_STORAGE_PREFIX}:cook-voice-control-enabled`;
export const DEFAULT_VOICE_COMMAND_COOLDOWN_MS = 1200;

export type VoiceCommandAction =
  | 'next'
  | 'previous'
  | 'repeat'
  | 'timer'
  | 'custom_timer'
  | 'pause_timer'
  | 'resume_timer'
  | 'restart_timer'
  | 'cancel_timer'
  | 'show_ingredients'
  | 'read_ingredients'
  | 'check'
  | 'help'
  | 'stop';

export interface VoiceCommandEvent {
  action: VoiceCommandAction;
  transcript: string;
  matchedKeyword: string;
  durationSeconds?: number;
  timerLabel?: string;
}

// Ambient typings for Web Speech Recognition API
interface SpeechRecognitionResultItem {
  transcript: string;
  confidence: number;
}

interface SpeechRecognitionResult {
  readonly length: number;
  [index: number]: SpeechRecognitionResultItem;
  isFinal: boolean;
}

interface SpeechRecognitionResultList {
  readonly length: number;
  [index: number]: SpeechRecognitionResult;
}

interface SpeechRecognitionEvent extends Event {
  resultIndex: number;
  results: SpeechRecognitionResultList;
}

interface SpeechRecognitionInstance {
  continuous: boolean;
  interimResults: boolean;
  lang: string;
  start(): void;
  stop(): void;
  abort(): void;
  onresult: ((event: SpeechRecognitionEvent) => void) | null;
  onerror: ((event: { error: string }) => void) | null;
  onend: (() => void) | null;
  onstart: (() => void) | null;
}

type SpeechRecognitionCtor = new () => SpeechRecognitionInstance;

declare global {
  interface Window {
    SpeechRecognition?: SpeechRecognitionCtor;
    webkitSpeechRecognition?: SpeechRecognitionCtor;
  }
}

@Service()
export class VoiceControlService {
  private recognition: SpeechRecognitionInstance | null = null;
  private feedbackTimer: ReturnType<typeof setTimeout> | null = null;
  private cooldownMs = DEFAULT_VOICE_COMMAND_COOLDOWN_MS;
  private lastCommandTime = 0;
  private lastProcessedTranscript = '';
  private lastTranscriptTime = 0;

  private readonly _isSupported = signal<boolean>(this.checkSupport());
  readonly isSupported = this._isSupported.asReadonly();

  private readonly _isListening = signal<boolean>(false);
  readonly isListening = this._isListening.asReadonly();

  private readonly _isEnabled = signal<boolean>(this.readInitialEnabledState());
  readonly isEnabled = this._isEnabled.asReadonly();

  private readonly _lastFeedback = signal<string | null>(null);
  readonly lastFeedback = this._lastFeedback.asReadonly();

  private readonly _errorMessage = signal<string | null>(null);
  readonly errorMessage = this._errorMessage.asReadonly();

  readonly command$ = new Subject<VoiceCommandEvent>();

  private checkSupport(): boolean {
    return (
      typeof window !== 'undefined' &&
      ('SpeechRecognition' in window || 'webkitSpeechRecognition' in window)
    );
  }

  private readInitialEnabledState(): boolean {
    if (typeof localStorage === 'undefined') return false;
    try {
      return localStorage.getItem(COOK_VOICE_STORAGE_KEY) === 'true';
    } catch {
      return false;
    }
  }

  private persistEnabled(enabled: boolean): void {
    this._isEnabled.set(enabled);
    if (typeof localStorage !== 'undefined') {
      try {
        localStorage.setItem(COOK_VOICE_STORAGE_KEY, enabled ? 'true' : 'false');
      } catch {
        // Storage access may be restricted
      }
    }
  }

  toggleListening(): boolean {
    if (this._isListening()) {
      this.stopListening();
      return false;
    } else {
      return this.startListening();
    }
  }

  startListening(): boolean {
    if (!this.checkSupport()) {
      this._errorMessage.set('Voice recognition is not supported in this browser.');
      return false;
    }

    if (this._isListening()) {
      return true;
    }

    try {
      const Ctor = window.SpeechRecognition || window.webkitSpeechRecognition;
      if (!Ctor) return false;

      this.recognition = new Ctor();
      this.recognition.continuous = true;
      this.recognition.interimResults = false;
      this.recognition.lang = (typeof navigator !== 'undefined' && navigator.language) || 'en-US';

      this.recognition.onstart = () => {
        this._isListening.set(true);
        this._errorMessage.set(null);
      };

      this.recognition.onresult = (event: SpeechRecognitionEvent) => {
        this.handleRecognitionResult(event);
      };

      this.recognition.onerror = (event: { error: string }) => {
        if (event.error === 'not-allowed' || event.error === 'service-not-allowed') {
          this._isListening.set(false);
          this._errorMessage.set(
            'Microphone access was denied. Please allow microphone in browser settings.',
          );
          this.persistEnabled(false);
        } else if (event.error !== 'no-speech') {
          this._errorMessage.set(`Voice error: ${event.error}`);
        }
      };

      this.recognition.onend = () => {
        // In continuous mode, browsers might terminate on silence; automatically resume if still listening
        if (this._isListening()) {
          try {
            this.recognition?.start();
          } catch {
            // Best effort restart
          }
        }
      };

      this.recognition.start();
      this._isListening.set(true);
      this.persistEnabled(true);
      this.setFeedback(
        'Listening for commands (e.g. "next", "back", "repeat", "timer", "done")...',
        3500,
      );
      return true;
    } catch {
      this._isListening.set(false);
      this._errorMessage.set('Failed to start voice recognition.');
      return false;
    }
  }

  stopListening(): void {
    this._isListening.set(false);
    this.persistEnabled(false);
    if (this.recognition) {
      try {
        this.recognition.stop();
      } catch {
        // Ignored
      }
      this.recognition = null;
    }
    this.resetCooldown();
    this.setFeedback('Voice control stopped', 2000);
  }

  setCooldownMs(ms: number): void {
    this.cooldownMs = Math.max(0, ms);
  }

  resetCooldown(): void {
    this.lastCommandTime = 0;
    this.lastProcessedTranscript = '';
    this.lastTranscriptTime = 0;
  }

  private handleRecognitionResult(event: SpeechRecognitionEvent): void {
    // If speech synthesis is currently reading aloud, ignore microphone to prevent feedback loop
    if (typeof window !== 'undefined' && window.speechSynthesis?.speaking) {
      return;
    }

    const now = Date.now();
    // Block recognition during cooldown period
    if (now - this.lastCommandTime < this.cooldownMs) {
      return;
    }

    for (let i = event.resultIndex; i < event.results.length; i++) {
      const res = event.results[i];
      if (!res) continue;

      // Reject interim hypothesis results to prevent premature or repeated multi-triggering
      if (res.isFinal === false) {
        continue;
      }

      if (res[0] && res[0].transcript) {
        const transcript = res[0].transcript;
        const normalized = transcript.trim().toLowerCase();

        // Suppress exact duplicate transcript received in rapid succession
        if (normalized === this.lastProcessedTranscript && now - this.lastTranscriptTime < 2000) {
          continue;
        }

        const matched = this.processTranscript(transcript, { enforceCooldown: true });
        if (matched) {
          // Break immediately after successfully matching a command in this event batch
          break;
        }
      }
    }
  }

  processTranscript(
    transcript: string,
    options?: { enforceCooldown?: boolean },
  ): VoiceCommandEvent | null {
    const raw = transcript.trim();
    if (!raw) return null;

    const now = Date.now();
    if (options?.enforceCooldown && now - this.lastCommandTime < this.cooldownMs) {
      return null;
    }

    // Lowercase and strip punctuation
    const normalized = raw
      .toLowerCase()
      .replace(/[.,!?;:]/g, ' ')
      .replace(/\s+/g, ' ')
      .trim();

    if (
      options?.enforceCooldown &&
      normalized === this.lastProcessedTranscript &&
      now - this.lastTranscriptTime < 2000
    ) {
      return null;
    }

    const command = this.matchCommand(normalized, raw);

    if (command) {
      this.lastCommandTime = now;
      this.lastProcessedTranscript = normalized;
      this.lastTranscriptTime = now;
      this.setFeedback(`Heard: "${raw}" → ${this.formatActionLabel(command.action)}`, 2500);
      this.command$.next(command);
      return command;
    } else {
      this.lastProcessedTranscript = normalized;
      this.lastTranscriptTime = now;
      this.setFeedback(`Heard: "${raw}" (unrecognized command)`, 2500);
      return null;
    }
  }

  private matchCommand(normalized: string, raw: string): VoiceCommandEvent | null {
    const words = normalized.split(' ');

    // 1. Next step: "next", "forward", "advance", "next step", "go next"
    if (
      words.includes('next') ||
      words.includes('forward') ||
      words.includes('advance') ||
      normalized.includes('next step')
    ) {
      return { action: 'next', transcript: raw, matchedKeyword: 'next' };
    }

    // 2. Previous step: "back", "previous", "prior", "last step", "go back"
    if (
      words.includes('back') ||
      words.includes('previous') ||
      words.includes('prior') ||
      normalized.includes('go back') ||
      normalized.includes('previous step')
    ) {
      return { action: 'previous', transcript: raw, matchedKeyword: 'previous' };
    }

    // 3. Read or Show Ingredients (before generic "read" / "repeat" so "read ingredients" matches here)
    if (
      normalized.includes('read ingredients') ||
      normalized.includes('read the ingredients') ||
      normalized.includes('what are the ingredients') ||
      normalized.includes('list ingredients') ||
      normalized.includes('list the ingredients')
    ) {
      return {
        action: 'read_ingredients',
        transcript: raw,
        matchedKeyword: 'read ingredients',
      };
    }

    if (
      normalized.includes('show ingredients') ||
      normalized.includes('open ingredients') ||
      normalized.includes('hide ingredients') ||
      normalized.includes('close ingredients') ||
      words.includes('ingredients')
    ) {
      return {
        action: 'show_ingredients',
        transcript: raw,
        matchedKeyword: 'ingredients',
      };
    }

    // 4. Repeat / Read step: "repeat", "read", "read step", "say again", "again"
    if (
      words.includes('repeat') ||
      words.includes('again') ||
      words.includes('read') ||
      words.includes('say') ||
      normalized.includes('read step') ||
      normalized.includes('say again')
    ) {
      return { action: 'repeat', transcript: raw, matchedKeyword: 'repeat' };
    }

    // 5. Timer commands
    // 5a. Resume timer: "resume timer", "unpause timer", "continue timer"
    if (
      normalized.includes('resume timer') ||
      normalized.includes('resume the timer') ||
      normalized.includes('unpause timer') ||
      normalized.includes('continue timer') ||
      ((words.includes('resume') || words.includes('unpause') || words.includes('continue')) &&
        words.includes('timer'))
    ) {
      return { action: 'resume_timer', transcript: raw, matchedKeyword: 'resume timer' };
    }

    // 5b. Pause timer: "pause timer", "pause the timer", "hold timer"
    if (
      !normalized.includes('unpause') &&
      (normalized.includes('pause timer') ||
        normalized.includes('pause the timer') ||
        normalized.includes('hold timer') ||
        ((words.includes('pause') || words.includes('hold')) && words.includes('timer')))
    ) {
      return { action: 'pause_timer', transcript: raw, matchedKeyword: 'pause timer' };
    }

    // 5c. Restart / Reset timer: "restart timer", "reset timer", "restart"
    if (
      normalized.includes('restart timer') ||
      normalized.includes('restart the timer') ||
      normalized.includes('reset timer') ||
      normalized.includes('reset the timer') ||
      ((words.includes('restart') || words.includes('reset')) && words.includes('timer')) ||
      words.includes('restart')
    ) {
      return { action: 'restart_timer', transcript: raw, matchedKeyword: 'restart timer' };
    }

    // 5d. Cancel / Stop / Dismiss timer: "cancel timer", "stop timer", "dismiss timer", "clear timer"
    if (
      normalized.includes('cancel timer') ||
      normalized.includes('cancel the timer') ||
      normalized.includes('stop timer') ||
      normalized.includes('stop the timer') ||
      normalized.includes('dismiss timer') ||
      normalized.includes('clear timer') ||
      normalized.includes('delete timer') ||
      normalized.includes('turn off timer') ||
      ((words.includes('cancel') ||
        words.includes('dismiss') ||
        words.includes('clear') ||
        words.includes('delete') ||
        words.includes('stop')) &&
        words.includes('timer'))
    ) {
      return { action: 'cancel_timer', transcript: raw, matchedKeyword: 'cancel timer' };
    }

    // 5e. Custom duration timer: "set a 5 minute timer", "timer for 90 seconds", "1 hour timer"
    if (words.includes('timer')) {
      const customDuration = this.parseDurationSecondsFromTranscript(normalized);
      if (customDuration !== null && customDuration > 0) {
        return {
          action: 'custom_timer',
          transcript: raw,
          matchedKeyword: 'custom timer',
          durationSeconds: customDuration,
          timerLabel: 'Voice Timer',
        };
      }
    }

    // 5f. Start timer: "timer", "start timer", "set timer"
    if (words.includes('timer') || normalized.includes('start timer')) {
      return { action: 'timer', transcript: raw, matchedKeyword: 'timer' };
    }

    // 5. Complete / Done / Check: "done", "check", "complete", "finished"
    if (
      words.includes('done') ||
      words.includes('check') ||
      words.includes('complete') ||
      words.includes('finished') ||
      normalized.includes('mark done')
    ) {
      return { action: 'check', transcript: raw, matchedKeyword: 'check' };
    }

    // 6. Help: "help", "commands"
    if (words.includes('help') || words.includes('command') || words.includes('commands')) {
      return { action: 'help', transcript: raw, matchedKeyword: 'help' };
    }

    // 7. Stop: "stop", "pause"
    if (words.includes('stop') || words.includes('pause')) {
      return { action: 'stop', transcript: raw, matchedKeyword: 'stop' };
    }

    return null;
  }

  private formatActionLabel(action: VoiceCommandAction): string {
    switch (action) {
      case 'next':
        return 'Next Step';
      case 'previous':
        return 'Previous Step';
      case 'repeat':
        return 'Repeat Step';
      case 'timer':
        return 'Start Timer';
      case 'custom_timer':
        return 'Start Custom Timer';
      case 'pause_timer':
        return 'Pause Timer';
      case 'resume_timer':
        return 'Resume Timer';
      case 'restart_timer':
        return 'Restart Timer';
      case 'cancel_timer':
        return 'Cancel Timer';
      case 'show_ingredients':
        return 'Toggle Ingredients';
      case 'read_ingredients':
        return 'Read Ingredients';
      case 'check':
        return 'Toggle Step Done';
      case 'help':
        return 'Help';
      case 'stop':
        return 'Stop';
    }
  }

  private parseDurationSecondsFromTranscript(normalized: string): number | null {
    const wordNumbers: Record<string, number> = {
      a: 1,
      an: 1,
      one: 1,
      two: 2,
      three: 3,
      four: 4,
      five: 5,
      six: 6,
      seven: 7,
      eight: 8,
      nine: 9,
      ten: 10,
      eleven: 11,
      twelve: 12,
      fifteen: 15,
      twenty: 20,
      thirty: 30,
      forty: 40,
      'forty five': 45,
      fifty: 50,
      sixty: 60,
      ninety: 90,
    };

    const parseAmount = (token: string): number | null => {
      const num = Number(token);
      if (Number.isFinite(num) && num > 0) return num;
      return wordNumbers[token.toLowerCase()] ?? null;
    };

    const unitPattern =
      /(\d+(?:\.\d+)?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|fifteen|twenty|thirty|forty(?:\s+five)?|fifty|sixty|ninety|an?)\s+(hours?|hrs?|minutes?|mins?|seconds?|secs?)\b/gi;

    let totalSeconds = 0;
    let matchedAny = false;
    let match: RegExpExecArray | null;
    while ((match = unitPattern.exec(normalized)) !== null) {
      const val = parseAmount(match[1].replace(/\s+/g, ' '));
      const unit = match[2].toLowerCase();
      if (val === null) continue;
      matchedAny = true;
      if (unit.startsWith('hour') || unit.startsWith('hr')) {
        totalSeconds += Math.round(val * 3600);
      } else if (unit.startsWith('min')) {
        totalSeconds += Math.round(val * 60);
      } else {
        totalSeconds += Math.round(val);
      }
    }

    return matchedAny && totalSeconds > 0 ? Math.min(86400, totalSeconds) : null;
  }

  setFeedback(message: string, durationMs = 2500): void {
    if (this.feedbackTimer) {
      clearTimeout(this.feedbackTimer);
      this.feedbackTimer = null;
    }
    this._lastFeedback.set(message);
    if (durationMs > 0) {
      this.feedbackTimer = setTimeout(() => {
        this._lastFeedback.set(null);
        this.feedbackTimer = null;
      }, durationMs);
    }
  }

  clearFeedback(): void {
    if (this.feedbackTimer) {
      clearTimeout(this.feedbackTimer);
      this.feedbackTimer = null;
    }
    this._lastFeedback.set(null);
  }
}
