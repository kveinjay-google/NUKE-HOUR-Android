package org.libsdl.app;

final class TouchCoordinates {
    static float normalize(float coordinate, int viewSize, float bufferSize) {
        float size = viewSize > 0 ? viewSize : bufferSize;
        return size > 0 ? Math.max(0f, Math.min(1f, coordinate / size)) : 0f;
    }
}
