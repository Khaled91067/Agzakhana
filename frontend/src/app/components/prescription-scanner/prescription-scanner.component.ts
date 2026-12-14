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
import { Subscription } from 'rxjs';
import {
  DrugSearchItem,
  ExtractionConfidence,
  PrescriptionScanResponse
} from '../../core/models/drug.models';
import { DrugApiService } from '../../core/services/drug-api.service';
import { I18nService } from '../../core/services/i18n.service';
import { BodyScrollLock } from '../../core/utils/body-scroll-lock';
import {
  captureVideoFrameAsJpeg,
  downscaleImageFile,
  rotateImageUrl90AsJpeg
} from '../../core/utils/canvas-image.utils';
import { DrugThumbnailComponent } from '../ui/drug-thumbnail/drug-thumbnail.component';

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
  private readonly scrollLock = new BodyScrollLock();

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
  private scanSub: Subscription | null = null;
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
      this.scrollLock.setLocked(open);
      if (open) {
        setTimeout(() => this.scannerPanel()?.nativeElement.focus(), 0);
      } else {
        this.stopCamera();
      }
    });
  }

  ngOnDestroy(): void {
    this.cancelInFlightScan();
    this.scrollLock.setLocked(false);
    this.stopCamera();
    const oldUrl = this.previewUrl();
    if (oldUrl) {
      URL.revokeObjectURL(oldUrl);
    }
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.isOpen()) {
      this.handleClose();
    }
  }

  handleClose(): void {
    this.cancelInFlightScan();
    this.stopCamera();
    this.close.emit();
  }

  private cancelInFlightScan(): void {
    if (this.scanSub) {
      this.scanSub.unsubscribe();
      this.scanSub = null;
    }
    this.isScanning.set(false);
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

  async capturePhoto(): Promise<void> {
    const video = this.cameraVideo()?.nativeElement;
    if (!video || video.videoWidth === 0 || video.videoHeight === 0) {
      this.cameraError.set(this.i18n.t('scanner.errCameraFrame'));
      return;
    }

    const file = await captureVideoFrameAsJpeg(video);
    this.stopCamera();

    if (!file) {
      this.cameraError.set(this.i18n.t('scanner.errCameraEncode'));
      return;
    }
    void this.selectFile(file, false);
  }

  async rotateImage(): Promise<void> {
    const currentUrl = this.previewUrl();
    if (!currentUrl || this.isScanning() || this.isRotating()) {
      return;
    }

    this.isRotating.set(true);
    try {
      const rotatedFile = await rotateImageUrl90AsJpeg(currentUrl, this.selectedFileName());
      if (!rotatedFile) {
        return;
      }

      this.selectedFile = rotatedFile;
      this.selectedFileName.set(rotatedFile.name);
      URL.revokeObjectURL(currentUrl);
      this.previewUrl.set(URL.createObjectURL(rotatedFile));
    } finally {
      this.isRotating.set(false);
    }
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

  private async selectFile(file: File, shouldDownscale = true): Promise<void> {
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

    const preparedFile = shouldDownscale ? await downscaleImageFile(file) : file;

    this.selectedFile = preparedFile;
    this.selectedFileName.set(preparedFile.name);
    this.scanError.set(null);

    const oldUrl = this.previewUrl();
    if (oldUrl) {
      URL.revokeObjectURL(oldUrl);
    }
    this.previewUrl.set(URL.createObjectURL(preparedFile));

    this.runScan();
  }

  runScan(): void {
    if (!this.selectedFile || this.isScanning()) {
      return;
    }

    this.cancelInFlightScan();
    this.isScanning.set(true);
    this.scanError.set(null);
    this.scanResult.set(null);
    this.selectedByRow.set({});

    this.scanSub = this.drugApi
      .scanPrescription(this.selectedFile)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.scanSub = null;
          this.scanResult.set(response);
          const initialSelection: Record<number, DrugSearchItem | null> = {};
          response.items.forEach((item, index) => {
            initialSelection[index] = item.matchedDrugs[0] ?? null;
          });
          this.selectedByRow.set(initialSelection);
          this.isScanning.set(false);
        },
        error: (err) => {
          this.scanSub = null;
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
