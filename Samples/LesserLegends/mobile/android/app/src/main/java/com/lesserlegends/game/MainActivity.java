package com.lesserlegends.game;

import android.os.Bundle;
import androidx.activity.EdgeToEdge;
import com.getcapacitor.Bridge;
import com.getcapacitor.BridgeActivity;

public class MainActivity extends BridgeActivity {

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        EdgeToEdge.enable(this);
        // Ignore the system font size: the game sizes its own text (app.css), and scaled text breaks its layout. The
        // bridge is null where the device has no usable web view.
        Bridge bridge = getBridge();
        if (bridge != null) {
            bridge.getWebView().getSettings().setTextZoom(100);
        }
    }
}
