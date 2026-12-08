import { CommonModule } from '@angular/common';
import {
  Component,
  DestroyRef,
  ElementRef,
  HostListener,
  OnDestroy,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  viewChild
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  DrugSearchItem,
  ExtractionConfidence,
  PrescriptionScanResponse
} from '../../core/models/drug.models';
import { DrugApiService } from '../../core/services/drug-api.service';
import { I18nService } from '../../core/services/i18n.service';
import { DrugThumbnailComponent } from '../drug-thumbnail/drug-thumbnail.component';

@Component({
  selector: 'app-prescription-scanner',
  standalone: true,
  imports: [CommonModule, DrugThumbnailComponent],
  templateUrl: './prescription-scanner.component.html'
})
export class PrescriptionScannerComponent implements OnDestroy {
  private readonly drugApi = inject(DrugApiService);
  private readonly destroyRef = inject(DestroyRef);
  readonly i18n = inject(I18nService);

  private readonly cameraVideo = viewChild<ElementRef<HTMLVideoElement>>('cameraVideo');
  private readonly nativeCameraInput = viewChild<ElementRef<HTMLInputElement>>('nativeCameraInput');
  private readonly scannerPanel = viewChild<ElementRef<HTMLElement>>('scannerPanel');
  private isScrollLocked = false;

  readonly isOpen = input.required<boolean>();
  readonly close = output<void>();
  readonly addDrugs = output<{ drugs: DrugSearchItem[]; optimize: boolean }>();

  readonly isDragging = signal(false);
  readonly isScanning = signal(false);
  readonly isRotating = signal(false);
  readonly scanError = signal<string | null>(null);
  readonly scanResult = signal<PrescriptionScanResponse | null>(null);
  readonly previewUrl = signal<string | null>(null);
  readonly selectedFileName = signal<string>('');

  readonly isCameraOpen = signal(false);
  readonly isStartingCamera = signal(false);
  readonly cameraError = signal<string | null>(null);
  readonly facingMode = signal<'environment' | 'user'>('environment');
  readonly hasMultipleCameras = signal(false);

  private selectedFile: File | null = null;
  private mediaStream: MediaStream | null = null;
  private cameraSessionId = 0;

  // Maps extracted item index -> chosen DrugSearchItem (or null if deselected)
  private readonly selectedByRow = signal<Record<number, DrugSearchItem | null>>({});

  readonly selectedCatalogDrugs = computed<DrugSearchItem[]>(() => {
    const map = this.selectedByRow();
    const unique = new Map<number, DrugSearchItem>();
    for (const drug of Object.values(map)) {
      if (drug) {
        unique.set(drug.id, drug);
      }
    }
    return Array.from(unique.values());
  });

  constructor() {
    effect(() => {
      const open = this.isOpen();
      this.setBodyScrollLock(open);
      if (open) {
        setTimeout(() => this.scannerPanel()?.nativeElement.focus(), 0);
      } else {
        this.stopCamera();
      }
    });
  }

  ngOnDestroy(): void {
    this.setBodyScrollLock(false);
    this.stopCamera();
    const oldUrl = this.previewUrl();
    if (oldUrl) {
      URL.revokeObjectURL(oldUrl);
    }
  }

  private setBodyScrollLock(lock: boolean): void {
    if (typeof document === 'undefined' || this.isScrollLocked === lock) {
      return;
    }
    this.isScrollLocked = lock;
    const current = Number(document.body.dataset['scrollLockCount'] || '0');
    const next = Math.max(0, current + (lock ? 1 : -1));
    document.body.dataset['scrollLockCount'] = String(next);
    document.body.style.overflow = next > 0 ? 'hidden' : '';
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.isOpen()) {
      this.handleClose();
    }
  }

  handleClose(): void {
    this.stopCamera();
    this.close.emit();
  }

  async openCamera(): Promise<void> {
    this.cameraError.set(null);
    this.scanError.set(null);

    if (typeof navigator === 'undefined' || !navigator.mediaDevices?.getUserMedia) {
      this.cameraError.set(this.i18n.t('scanner.errCameraUnavailable'));
      this.triggerNativeCamera();
      return;
    }

    await this.startCameraStream(this.facingMode());
  }

  async switchCamera(): Promise<void> {
    const nextMode: 'environment' | 'user' = this.facingMode() === 'environment' ? 'user' : 'environment';
    this.facingMode.set(nextMode);
    await this.startCameraStream(nextMode);
  }

  cancelCamera(): void {
    this.stopCamera();
  }

  triggerNativeCamera(): void {
    this.nativeCameraInput()?.nativeElement.click();
  }

  capturePhoto(): void {
    const video = this.cameraVideo()?.nativeElement;
    if (!video || video.videoWidth === 0 || video.videoHeight === 0) {
      this.cameraError.set(this.i18n.t('scanner.errCameraFrame'));
      return;
    }

    const maxDimension = 2048;
    const scale = Math.min(1, maxDimension / Math.max(video.videoWidth, video.videoHeight));
    const width = Math.round(video.videoWidth * scale);
    const height = Math.round(video.videoHeight * scale);

    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;

    const ctx = canvas.getContext('2d');
    if (!ctx) {
      this.cameraError.set(this.i18n.t('scanner.errCameraCapture'));
      this.stopCamera();
      return;
    }

    ctx.drawImage(video, 0, 0, width, height);
    this.stopCamera();

    canvas.toBlob(
      (blob) => {
        if (!blob) {
          this.cameraError.set(this.i18n.t('scanner.errCameraEncode'));
          return;
        }
        const file = new File([blob], `prescription-${Date.now()}.jpg`, { type: 'image/jpeg' });
        this.selectFile(file);
      },
      'image/jpeg',
      0.92
    );
  }

  rotateImage(): void {
    const currentUrl = this.previewUrl();
    if (!currentUrl || this.isScanning() || this.isRotating()) {
      return;
    }

    this.isRotating.set(true);
    const img = new Image();
    img.onload = () => {
      try {
        const maxDimension = 2048;
        const scale = Math.min(1, maxDimension / Math.max(img.naturalWidth, img.naturalHeight));
        const srcW = Math.round(img.naturalWidth * scale);
        const srcH = Math.round(img.naturalHeight * scale);

        const canvas = document.createElement('canvas');
        canvas.width = srcH;
        canvas.height = srcW;

        const ctx = canvas.getContext('2d');
        if (!ctx) {
          this.isRotating.set(false);
          return;
        }

        ctx.translate(canvas.width / 2, canvas.height / 2);
        ctx.rotate(Math.PI / 2);
        ctx.drawImage(img, -srcW / 2, -srcH / 2, srcW, srcH);

        canvas.toBlob(
          (blob) => {
            this.isRotating.set(false);
            if (!blob) {
              return;
            }
            const baseName = (this.selectedFileName() || 'prescription.jpg').replace(/\.[^.]+$/, '');
            const rotatedFile = new File([blob], `${baseName}.jpg`, { type: 'image/jpeg' });
            this.selectedFile = rotatedFile;
            this.selectedFileName.set(rotatedFile.name);

            const oldUrl = this.previewUrl();
            if (oldUrl) {
              URL.revokeObjectURL(oldUrl);
            }
            this.previewUrl.set(URL.createObjectURL(rotatedFile));
          },
          'image/jpeg',
          0.92
        );
      } catch {
        this.isRotating.set(false);
      }
    };
    img.onerror = () => {
      this.isRotating.set(false);
    };
    img.src = currentUrl;
  }

  private async startCameraStream(mode: 'environment' | 'user'): Promise<void> {
    this.stopCamera();
    const sessionId = ++this.cameraSessionId;

    this.isCameraOpen.set(true);
    this.isStartingCamera.set(true);
    this.cameraError.set(null);

    try {
      const stream = await navigator.mediaDevices.getUserMedia({
        video: {
          facingMode: { ideal: mode },
          width: { ideal: 1920 },
          height: { ideal: 1080 }
        },
        audio: false
      });

      // Guard against modal close or cancel while getUserMedia was pending
      if (sessionId !== this.cameraSessionId || !this.isOpen()) {
        stream.getTracks().forEach((t) => t.stop());
        return;
      }

      this.mediaStream = stream;

      // Detect whether multiple cameras exist for the Switch button
      try {
        const devices = await navigator.mediaDevices.enumerateDevices();
        const videoInputs = devices.filter((d) => d.kind === 'videoinput');
        this.hasMultipleCameras.set(videoInputs.length > 1);
      } catch {
        this.hasMultipleCameras.set(false);
      }

      // Attach stream once Angular renders the <video> element
      setTimeout(() => {
        if (sessionId !== this.cameraSessionId || !this.mediaStream) {
          return;
        }
        const videoEl = this.cameraVideo()?.nativeElement;
        if (videoEl) {
          videoEl.srcObject = this.mediaStream;
          void videoEl.play().catch(() => {});
        }
        this.isStartingCamera.set(false);
      }, 0);
    } catch (err) {
      if (sessionId !== this.cameraSessionId) {
        return;
      }
      this.stopCamera();
      this.cameraError.set(this.describeCameraError(err));
    }
  }

  private stopCamera(): void {
    this.cameraSessionId++;
    if (this.mediaStream) {
      this.mediaStream.getTracks().forEach((track) => track.stop());
      this.mediaStream = null;
    }
    const videoEl = this.cameraVideo()?.nativeElement;
    if (videoEl) {
      videoEl.srcObject = null;
    }
    this.isCameraOpen.set(false);
    this.isStartingCamera.set(false);
  }

  private describeCameraError(err: unknown): string {
    const name = (err as { name?: string } | null)?.name;
    switch (name) {
      case 'NotAllowedError':
      case 'PermissionDeniedError':
        return this.i18n.t('scanner.errCameraDenied');
      case 'NotFoundError':
      case 'DevicesNotFoundError':
        return this.i18n.t('scanner.errCameraNotFound');
      case 'NotReadableError':
      case 'TrackStartError':
        return this.i18n.t('scanner.errCameraInUse');
      default:
        return this.i18n.t('scanner.errCameraGeneric');
    }
  }

  onDragOver(event: DragEvent): void {
    event.preventDefault();
    this.isDragging.set(true);
  }

  onDragLeave(event: DragEvent): void {
    event.preventDefault();
    this.isDragging.set(false);
  }

  onDrop(event: DragEvent): void {
    event.preventDefault();
    this.isDragging.set(false);
    const file = event.dataTransfer?.files?.[0];
    if (file) {
      this.selectFile(file);
    }
  }

  onFileInputChange(event: Event): void {
    const inputEl = event.target as HTMLInputElement;
    const file = inputEl.files?.[0];
    if (file) {
      this.selectFile(file);
    }
    inputEl.value = '';
  }

  private selectFile(file: File): void {
    this.cameraError.set(null);
    const allowed = ['image/jpeg', 'image/png', 'image/webp'];
    if (!allowed.includes(file.type)) {
      this.scanError.set(this.i18n.t('scanner.errFileType'));
      return;
    }
    if (file.size > 10 * 1024 * 1024) {
      this.scanError.set(this.i18n.t('scanner.errFileSize'));
      return;
    }

    this.selectedFile = file;
    this.selectedFileName.set(file.name);
    this.scanError.set(null);

    const oldUrl = this.previewUrl();
    if (oldUrl) {
      URL.revokeObjectURL(oldUrl);
    }
    this.previewUrl.set(URL.createObjectURL(file));

    this.runScan();
  }

  runScan(): void {
    if (!this.selectedFile || this.isScanning()) {
      return;
    }

    this.isScanning.set(true);
    this.scanError.set(null);
    this.scanResult.set(null);
    this.selectedByRow.set({});

    this.drugApi
      .scanPrescription(this.selectedFile)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.scanResult.set(response);
          const initialSelection: Record<number, DrugSearchItem | null> = {};
          response.items.forEach((item, index) => {
            initialSelection[index] = item.matchedDrugs[0] ?? null;
          });
          this.selectedByRow.set(initialSelection);
          this.isScanning.set(false);
        },
        error: (err) => {
          this.isScanning.set(false);
          const msg = err?.error?.detail || err?.error?.message || this.i18n.t('scanner.errScanFailed');
          this.scanError.set(msg);
        }
      });
  }

  isMatchSelected(rowIndex: number, drugId: number): boolean {
    return this.selectedByRow()[rowIndex]?.id === drugId;
  }

  toggleMatchSelection(rowIndex: number, drug: DrugSearchItem): void {
    this.selectedByRow.update((current) => ({
      ...current,
      [rowIndex]: current[rowIndex]?.id === drug.id ? null : drug
    }));
  }

  emitSelected(optimize: boolean): void {
    const drugs = this.selectedCatalogDrugs();
    if (drugs.length === 0) {
      return;
    }
    this.addDrugs.emit({ drugs, optimize });
    this.close.emit();
  }

  getConfidenceClasses(confidence: ExtractionConfidence): string {
    switch (confidence) {
      case 'high':
        return 'bg-blue-50 text-[#0B1F3A] ring-1 ring-blue-200 dark:bg-blue-950/60 dark:text-blue-200 dark:ring-blue-800/70';
      case 'low':
        return 'bg-rose-50 text-rose-700 ring-1 ring-rose-200 dark:bg-rose-950/60 dark:text-rose-300 dark:ring-rose-800/70';
      case 'medium':
      default:
        return 'bg-amber-50 text-amber-800 ring-1 ring-amber-200 dark:bg-amber-950/60 dark:text-amber-300 dark:ring-amber-800/70';
    }
  }

  getConfidenceLabel(confidence: ExtractionConfidence): string {
    switch (confidence) {
      case 'high':
        return this.i18n.t('scanner.confidenceHigh');
      case 'low':
        return this.i18n.t('scanner.confidenceLow');
      case 'medium':
      default:
        return this.i18n.t('scanner.confidenceMedium');
    }
  }

  formatPrice(price: number | null): string {
    return this.i18n.formatPrice(price);
  }
}
