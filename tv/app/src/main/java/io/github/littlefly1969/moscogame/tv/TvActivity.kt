package io.github.littlefly1969.moscogame.tv

import android.annotation.SuppressLint
import android.app.Activity
import android.os.Build
import android.os.Bundle
import android.view.KeyEvent
import android.view.View
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.view.WindowManager
import android.webkit.CookieManager
import android.webkit.ServiceWorkerController
import android.webkit.WebSettings
import android.webkit.WebView
import android.widget.Button
import android.widget.FrameLayout
import android.widget.TextView

class TvActivity : Activity() {
    private val updates by lazy { TvUpdates(this, ::openDisplay) }
    private val origin = TvOrigin(BuildConfig.TV_ORIGIN)
    private lateinit var screen: FrameLayout
    private lateinit var statusPanel: View
    private lateinit var statusMessage: TextView
    private lateinit var retry: Button
    private var webView: WebView? = null
    private val onTimeout = Runnable {
        webView?.let { showWebError(it, R.string.web_connection_error) }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.tv_activity)
        screen = findViewById(R.id.tv_screen)
        statusPanel = findViewById(R.id.tv_status)
        statusMessage = findViewById(R.id.tv_status_message)
        retry = findViewById(R.id.tv_retry)
        retry.setOnClickListener { openDisplay() }
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        enterFullscreen()
    }

    override fun onStart() {
        super.onStart()
        openDisplay()
        updates.start()
    }

    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        if (event.keyCode != KeyEvent.KEYCODE_MENU) return super.dispatchKeyEvent(event)
        if (event.action == KeyEvent.ACTION_DOWN && event.repeatCount == 0) updates.showMenu()
        return true
    }

    override fun onStop() {
        updates.stop()
        super.onStop()
        if (webView != null) {
            CookieManager.getInstance().flush()
        }
        closeDisplay()
    }

    override fun onDestroy() {
        updates.close()
        super.onDestroy()
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) enterFullscreen()
    }

    private fun openDisplay() {
        closeDisplay()
        showStatus(R.string.web_loading, canRetry = false)

        val view = try {
            WebView(this)
        } catch (_: RuntimeException) {
            showStatus(R.string.web_unavailable, canRetry = true)
            return
        }
        webView = view
        configureWebView(view)
        screen.addView(view, 0, FrameLayout.LayoutParams(
            FrameLayout.LayoutParams.MATCH_PARENT,
            FrameLayout.LayoutParams.MATCH_PARENT,
        ))
        screen.postDelayed(onTimeout, LOAD_TIMEOUT_MS)
        view.loadUrl(origin.startUrl)
    }

    @SuppressLint("SetJavaScriptEnabled")
    private fun configureWebView(view: WebView) {
        // The only rendered document is the first-party React TV application.
        with(view.settings) {
            javaScriptEnabled = true
            domStorageEnabled = true
            allowFileAccess = false
            allowContentAccess = false
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            cacheMode = WebSettings.LOAD_NO_CACHE
            javaScriptCanOpenWindowsAutomatically = false
            setSupportMultipleWindows(false)
            safeBrowsingEnabled = true
            mediaPlaybackRequiresUserGesture = true
        }
        WebView.setWebContentsDebuggingEnabled(false)
        CookieManager.getInstance().apply {
            setAcceptCookie(true)
            setAcceptThirdPartyCookies(view, false)
        }
        ServiceWorkerController.getInstance().apply {
            serviceWorkerWebSettings.allowFileAccess = false
            serviceWorkerWebSettings.allowContentAccess = false
            serviceWorkerWebSettings.blockNetworkLoads = true
            setServiceWorkerClient(BlockedServiceWorkerClient())
        }

        view.importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS
        view.isFocusable = true
        view.isFocusableInTouchMode = true
        view.setBackgroundColor(getColor(R.color.tv_background))
        view.webViewClient = TvWebViewClient(origin, ::onDisplayReady, ::showWebError, ::onRendererGone)
    }

    private fun onDisplayReady(view: WebView) {
        if (webView === view && retry.visibility != View.VISIBLE) {
            screen.removeCallbacks(onTimeout)
            statusPanel.visibility = View.GONE
            view.requestFocus()
        }
    }

    private fun showWebError(view: WebView, message: Int) {
        if (webView !== view || retry.visibility == View.VISIBLE) return
        screen.removeCallbacks(onTimeout)
        showStatus(message, canRetry = true)
        view.stopLoading()
        view.visibility = View.GONE
    }

    private fun onRendererGone(view: WebView) {
        if (webView === view) {
            screen.removeCallbacks(onTimeout)
            webView = null
            screen.removeView(view)
            view.destroy()
            showStatus(R.string.web_unavailable, canRetry = true)
        }
    }

    private fun closeDisplay() {
        screen.removeCallbacks(onTimeout)
        val view = webView ?: return
        webView = null
        screen.removeView(view)
        view.stopLoading()
        view.destroy()
    }

    private fun showStatus(message: Int, canRetry: Boolean) {
        statusMessage.setText(message)
        statusPanel.visibility = View.VISIBLE
        retry.visibility = if (canRetry) View.VISIBLE else View.GONE
        if (canRetry) retry.requestFocus()
    }

    @Suppress("DEPRECATION")
    private fun enterFullscreen() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            window.insetsController?.apply {
                hide(WindowInsets.Type.systemBars())
                systemBarsBehavior = WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            }
        } else {
            window.decorView.systemUiVisibility = View.SYSTEM_UI_FLAG_FULLSCREEN or
                View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
        }
    }

    private companion object {
        const val LOAD_TIMEOUT_MS = 20_000L
    }
}
