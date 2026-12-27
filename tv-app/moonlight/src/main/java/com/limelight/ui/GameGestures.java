package com.limelight.ui;

public interface GameGestures {
    void toggleKeyboard();

    // Lynk change (2026-12-27): the legend shown on the PC's desktop, see LynkDesktopLegend.
    default void toggleLynkLegend() {}
    default void onLynkMouseMode(boolean mouse) {}
}
