package com.limelight;

import android.app.Activity;
import android.graphics.drawable.GradientDrawable;
import android.view.Gravity;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.TextView;

/** Lynk addition (2026-12-27): what the gamepad does on the PC's desktop, over the picture until the user hides it. */
public final class LynkDesktopLegend {
    public static final String EXTRA_MOUSE = "lynk.legend.mouse";
    public static final String EXTRA_GAMEPAD = "lynk.legend.gamepad";
    private static final int GAMEPAD_NOTE_MS = 5000;

    private final TextView view;
    private final String mouseText;
    private final String gamepadText;
    private final Runnable hide;
    private boolean wanted = true;

    /** Null when the stream was started without a legend: a game, or no gamepad connected. */
    public static LynkDesktopLegend attach(Activity activity) {
        String mouse = activity.getIntent().getStringExtra(EXTRA_MOUSE);
        String gamepad = activity.getIntent().getStringExtra(EXTRA_GAMEPAD);
        return mouse == null || gamepad == null ? null : new LynkDesktopLegend(activity, mouse, gamepad);
    }

    private LynkDesktopLegend(Activity activity, String mouseText, String gamepadText) {
        this.mouseText = mouseText;
        this.gamepadText = gamepadText;
        float dp = activity.getResources().getDisplayMetrics().density;

        GradientDrawable background = new GradientDrawable();
        background.setColor(0xE6121A2B);
        background.setCornerRadius(16 * dp);

        view = new TextView(activity);
        view.setBackground(background);
        view.setTextColor(0xFFF1F5F9);
        view.setTextSize(16);
        view.setLineSpacing(4 * dp, 1);
        view.setPadding((int) (20 * dp), (int) (16 * dp), (int) (20 * dp), (int) (16 * dp));
        view.setMaxWidth((int) (460 * dp));
        view.setText(mouseText);
        // It must never take input or focus from the picture.
        view.setClickable(false);
        view.setFocusable(false);
        hide = () -> view.setVisibility(View.GONE);

        FrameLayout.LayoutParams place = new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.WRAP_CONTENT, FrameLayout.LayoutParams.WRAP_CONTENT, Gravity.BOTTOM | Gravity.END);
        // Above the taskbar.
        place.setMargins(0, 0, (int) (32 * dp), (int) (64 * dp));
        activity.addContentView(view, place);
    }

    public void toggle() {
        wanted = !wanted;
        view.setVisibility(wanted ? View.VISIBLE : View.GONE);
    }

    /** As a gamepad the button that hides the legend belongs to the PC, so only a short note is shown. */
    public void mouseMode(boolean mouse) {
        view.removeCallbacks(hide);
        view.setText(mouse ? mouseText : gamepadText);
        view.setVisibility(mouse && !wanted ? View.GONE : View.VISIBLE);
        if (!mouse) {
            view.postDelayed(hide, GAMEPAD_NOTE_MS);
        }
    }
}
