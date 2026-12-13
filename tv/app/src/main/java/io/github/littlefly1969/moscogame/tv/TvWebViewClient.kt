package io.github.littlefly1969.moscogame.tv

import android.graphics.Bitmap
import android.net.http.SslError
import android.webkit.RenderProcessGoneDetail
import android.webkit.ServiceWorkerClient
import android.webkit.SslErrorHandler
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebView
import android.webkit.WebViewClient
import java.io.ByteArrayInputStream

internal class TvWebViewClient(
    private val origin: TvOrigin,
    private val onLoaded: (WebView) -> Unit,
    private val onError: (WebView, Int) -> Unit,
    private val onRendererGone: (WebView) -> Unit,
) : WebViewClient() {
    private var loadingDocument = true

    override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
        val url = request.url.toString()
        if (!request.isForMainFrame) return !origin.allowsResource(url)

        val allowed = origin.allowsDocument(url)
        if (!allowed && request.isRedirect) {
            onError(view, R.string.web_origin_error)
        }
        return !allowed
    }

    override fun shouldInterceptRequest(
        view: WebView,
        request: WebResourceRequest,
    ): WebResourceResponse? {
        val url = request.url.toString()
        val allowed = if (request.isForMainFrame) origin.allowsDocument(url) && request.method == "GET"
        else origin.allowsResource(url)
        return if (allowed) null else blockedResponse()
    }

    override fun onPageStarted(view: WebView, url: String, favicon: Bitmap?) {
        if (!origin.allowsDocument(url)) {
            onError(view, R.string.web_origin_error)
        } else {
            loadingDocument = true
        }
    }

    override fun onPageFinished(view: WebView, url: String) {
        if (origin.allowsDocument(url)) {
            loadingDocument = false
            onLoaded(view)
        }
    }

    override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
        if (isPageLoadFailure(request)) {
            val message = if (error.errorCode == ERROR_FAILED_SSL_HANDSHAKE) R.string.web_tls_error
            else R.string.web_connection_error
            onError(view, message)
        }
    }

    override fun onReceivedHttpError(
        view: WebView,
        request: WebResourceRequest,
        errorResponse: WebResourceResponse,
    ) {
        if (isPageLoadFailure(request)) {
            onError(view, R.string.web_connection_error)
        }
    }

    override fun onReceivedSslError(view: WebView, handler: SslErrorHandler, error: SslError) {
        handler.cancel()
        if (error.url?.let(origin::allowsDocument) == true) {
            onError(view, R.string.web_tls_error)
        }
    }

    override fun onRenderProcessGone(view: WebView, detail: RenderProcessGoneDetail): Boolean {
        onRendererGone(view)
        return true
    }

    private fun isPageLoadFailure(request: WebResourceRequest): Boolean {
        if (request.isForMainFrame) return true
        if (!loadingDocument || !origin.allowsResource(request.url.toString())) return false
        val path = request.url.path ?: return false
        return path.endsWith(".js") || path.endsWith(".css")
    }
}

internal class BlockedServiceWorkerClient : ServiceWorkerClient() {
    override fun shouldInterceptRequest(request: WebResourceRequest): WebResourceResponse =
        blockedResponse()
}

private fun blockedResponse() =
    WebResourceResponse("text/plain", "UTF-8", 403, "Forbidden", emptyMap(), ByteArrayInputStream(byteArrayOf()))
