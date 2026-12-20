package io.github.littlefly1969.moscogame.tv

import org.junit.Assert.*
import org.junit.Test
import java.io.ByteArrayOutputStream

class TvReleaseTest {
    private val digest = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
    private val release = TvRelease.parse("2 $digest\n".byteInputStream())

    @Test
    fun acceptsOnlyTheBoundedVersionAndDigest() {
        assertEquals(2, release.code)
        assertEquals(digest, release.sha256)
        for (invalid in listOf("0 $digest", "2147483648 $digest", "2 bad", "2 $digest\nhttps://other.invalid",
            "<html>", "2 $digest\n3 $digest", "1 ".repeat(100))) {
            assertTrue(runCatching { TvRelease.parse(invalid.byteInputStream()) }.isFailure)
        }
    }

    @Test
    fun rejectsMissingTruncatedOrTamperedPackages() {
        val out = ByteArrayOutputStream()
        release.copyVerified("abc".byteInputStream(), out)
        assertEquals("abc", out.toString("UTF-8"))
        for (bad in listOf("", "ab", "abd", "abcd")) {
            assertTrue(runCatching { release.copyVerified(bad.byteInputStream(), out) }.isFailure)
        }
    }

    @Test
    fun onlySameIdentityCanReinstallOrUpgrade() {
        val key = byteArrayOf(1, 2)
        fun accepts(installed: Long = 1, apk: Long = 2, id: String = "tv", signer: ByteArray = key) =
            release.accepts("tv", installed, key, id, apk, signer)
        assertTrue(accepts())
        assertTrue(accepts(installed = 2))
        assertFalse(accepts(installed = 3))
        assertFalse(accepts(apk = 3))
        assertFalse(accepts(id = "another"))
        assertFalse(accepts(signer = byteArrayOf(1)))
        assertFalse(accepts(signer = byteArrayOf()))
    }
}
