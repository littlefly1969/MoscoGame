package io.github.littlefly1969.moscogame.tv

import java.net.URI

internal class TvOrigin(value: String) {
    private val origin = URI(value)
    val startUrl = origin.resolve("/tv").toASCIIString()

    fun allowsDocument(value: String): Boolean {
        val url = parseUrl(value) ?: return false
        return isSameOrigin(url) &&
            url.rawPath == "/tv" && url.rawQuery == null && url.rawFragment == null
    }

    fun allowsResource(value: String): Boolean {
        val url = parseUrl(value) ?: return false
        return isSameOrigin(url)
    }

    private fun isSameOrigin(url: URI): Boolean {
        val port = if (url.port == -1) 443 else url.port
        val originPort = if (origin.port == -1) 443 else origin.port
        return url.scheme.equals("https", ignoreCase = true) &&
            url.host.equals(origin.host, ignoreCase = true) &&
            url.rawUserInfo == null &&
            port == originPort
    }

    private fun parseUrl(value: String): URI? =
        runCatching { URI(value) }.getOrNull()
}
