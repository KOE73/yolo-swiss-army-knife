(async () => {
    const canvas = document.getElementById('material-image');
    if (!canvas) return;
    try {
        const response = await fetch(canvas.dataset.src, {mode: 'same-origin'});
        if (!response.ok) throw new Error('Preview failed');
        const bitmap = await createImageBitmap(await response.blob());
        try {
            canvas.width = bitmap.width;
            canvas.height = bitmap.height;
            canvas.getContext('2d').drawImage(bitmap, 0, 0);
        } finally {
            bitmap.close();
        }
        const annotated = response.headers.get('X-Ysak-Annotated') === 'true';
        document.getElementById(annotated ? 'use-material' : 'material-negative').hidden = false;
    } catch {
        document.getElementById('material-image-error').hidden = false;
    }
})();
