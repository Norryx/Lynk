package com.limelight;

/**
 * Lynk addition (2026-12-16): counts gamepad events and how long each waited between Android reading it
 * and the stream screen handling it. The wait over Bluetooth before Android reads it is not visible here.
 */
public final class LynkInputStats {
    private static int events;
    private static long totalDelayMs;
    private static long maxDelayMs;

    private LynkInputStats() {
    }

    public static synchronized void record(long delayMs) {
        events++;
        totalDelayMs += delayMs;
        maxDelayMs = Math.max(maxDelayMs, delayMs);
    }

    /** Returns {events, average delay, longest delay} since the last call and starts over. */
    public static synchronized long[] drain() {
        long[] result = {events, events == 0 ? 0 : totalDelayMs / events, maxDelayMs};
        events = 0;
        totalDelayMs = 0;
        maxDelayMs = 0;
        return result;
    }
}
