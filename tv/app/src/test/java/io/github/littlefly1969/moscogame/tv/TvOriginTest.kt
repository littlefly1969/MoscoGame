package io.github.littlefly1969.moscogame.tv

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class TvOriginTest {
    private val origin = TvOrigin("https://tv.moscogame.example")

    @Test
    fun limitsTopLevelDocumentsToTheExactTvRoute() {
        assertEquals("https://tv.moscogame.example/tv", origin.startUrl)
        assertTrue(origin.allowsDocument(origin.startUrl))
        assertTrue(origin.allowsDocument("https://TV.MOSCOGAME.EXAMPLE:443/tv"))
        for (path in listOf("/", "/login", "/tv/", "/%74v", "/a/../tv", "/tv?room=abc", "/tv#abc")) {
            assertFalse(path, origin.allowsDocument("https://tv.moscogame.example$path"))
        }
    }

    @Test
    fun boundsApiAndAssetRequestsToTheConfiguredHttpsOrigin() {
        assertTrue(origin.allowsResource("https://tv.moscogame.example/api/tv/check"))
        assertTrue(origin.allowsResource("https://tv.moscogame.example/assets/tv.js?v=1"))
        for (value in listOf(
            "http://tv.moscogame.example/tv",
            "https://tv.moscogame.example.evil.example/tv",
            "https://evil.example/tv",
            "https://tv.moscogame.example./tv",
            "https://tv.moscogame.example:444/tv",
            "https://tv.moscogame.example@evil.example/tv",
            "https://evil.example@tv.moscogame.example/tv",
            "https://tv.moscogame.example\\@evil.example/tv",
            "//tv.moscogame.example/tv",
            "file:///tv",
            "content://tv.moscogame.example/tv",
            "intent://tv.moscogame.example/tv",
            "data:text/html,test",
        )) {
            assertFalse(value, origin.allowsDocument(value))
            assertFalse(value, origin.allowsResource(value))
        }
    }

    @Test
    fun treatsTheNonDefaultPortAsPartOfTheOrigin() {
        val custom = TvOrigin("https://tv.moscogame.example:8443")
        assertTrue(custom.allowsDocument(custom.startUrl))
        assertFalse(custom.allowsResource("https://tv.moscogame.example/api/tv/check"))
    }
}
