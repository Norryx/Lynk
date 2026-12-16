package com.limelight;

/**
 * Lynk addition (2026-12-16): hands the running stream's statistics to the app, about once a second.
 * Nothing is collected while no listener is set. Calls arrive on streaming threads, so they must return quickly.
 */
public final class LynkStreamStats {
    public interface Listener {
        void onSample(double videoMbps, int framesReceived, int framesLost, int rttMs, int rttVarianceMs,
                      double decodeMs, double hostMs);

        void onConnectionStatus(boolean weak);

        void onControllerChange(String change);
    }

    public static volatile Listener listener;

    private LynkStreamStats() {
    }
}
