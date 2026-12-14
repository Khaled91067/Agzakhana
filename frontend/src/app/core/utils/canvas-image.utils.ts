const DEFAULT_MAX_DIMENSION = 1600;
const DEFAULT_JPEG_QUALITY = 0.85;

function canvasToJpegBlob(canvas: HTMLCanvasElement, quality = DEFAULT_JPEG_QUALITY): Promise<Blob | null> {
  return new Promise((resolve) => canvas.toBlob((blob) => resolve(blob), 'image/jpeg', quality));
}

function loadImage(src: string): Promise<HTMLImageElement | null> {
  return new Promise((resolve) => {
    const img = new Image();
    img.onload = () => resolve(img);
    img.onerror = () => resolve(null);
    img.src = src;
  });
}

export async function captureVideoFrameAsJpeg(
  video: HTMLVideoElement,
  maxDimension = DEFAULT_MAX_DIMENSION,
  quality = DEFAULT_JPEG_QUALITY
): Promise<File | null> {
  if (video.videoWidth === 0 || video.videoHeight === 0) {
    return null;
  }

  const scale = Math.min(1, maxDimension / Math.max(video.videoWidth, video.videoHeight));
  const width = Math.max(1, Math.round(video.videoWidth * scale));
  const height = Math.max(1, Math.round(video.videoHeight * scale));

  const canvas = document.createElement('canvas');
  canvas.width = width;
  canvas.height = height;

  const ctx = canvas.getContext('2d');
  if (!ctx) {
    return null;
  }

  ctx.drawImage(video, 0, 0, width, height);
  const blob = await canvasToJpegBlob(canvas, quality);
  return blob ? new File([blob], `prescription-${Date.now()}.jpg`, { type: 'image/jpeg' }) : null;
}

export async function rotateImageUrl90AsJpeg(
  imageUrl: string,
  fileName: string,
  maxDimension = DEFAULT_MAX_DIMENSION,
  quality = DEFAULT_JPEG_QUALITY
): Promise<File | null> {
  const img = await loadImage(imageUrl);
  if (!img) {
    return null;
  }

  const scale = Math.min(1, maxDimension / Math.max(img.naturalWidth, img.naturalHeight));
  const srcW = Math.max(1, Math.round(img.naturalWidth * scale));
  const srcH = Math.max(1, Math.round(img.naturalHeight * scale));

  const canvas = document.createElement('canvas');
  canvas.width = srcH;
  canvas.height = srcW;

  const ctx = canvas.getContext('2d');
  if (!ctx) {
    return null;
  }

  ctx.translate(canvas.width / 2, canvas.height / 2);
  ctx.rotate(Math.PI / 2);
  ctx.drawImage(img, -srcW / 2, -srcH / 2, srcW, srcH);

  const blob = await canvasToJpegBlob(canvas, quality);
  if (!blob) {
    return null;
  }

  const baseName = (fileName || 'prescription.jpg').replace(/\.[^.]+$/, '') || 'prescription';
  return new File([blob], `${baseName}.jpg`, { type: 'image/jpeg' });
}

export async function downscaleImageFile(
  file: File,
  maxDimension = DEFAULT_MAX_DIMENSION,
  quality = DEFAULT_JPEG_QUALITY
): Promise<File> {
  const objectUrl = URL.createObjectURL(file);
  try {
    const img = await loadImage(objectUrl);
    if (!img) {
      return file;
    }

    const maxSide = Math.max(img.naturalWidth, img.naturalHeight);
    if (maxSide <= maxDimension && file.size <= 1.5 * 1024 * 1024 && file.type === 'image/jpeg') {
      return file;
    }

    const scale = Math.min(1, maxDimension / maxSide);
    const width = Math.max(1, Math.round(img.naturalWidth * scale));
    const height = Math.max(1, Math.round(img.naturalHeight * scale));

    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;

    const ctx = canvas.getContext('2d');
    if (!ctx) {
      return file;
    }

    ctx.drawImage(img, 0, 0, width, height);
    const blob = await canvasToJpegBlob(canvas, quality);
    if (!blob || blob.size >= file.size) {
      return file;
    }

    const baseName = file.name.replace(/\.[^.]+$/, '') || 'prescription';
    return new File([blob], `${baseName}.jpg`, { type: 'image/jpeg' });
  } catch {
    return file;
  } finally {
    URL.revokeObjectURL(objectUrl);
  }
}
