package io.github.littlefly1969.moscogame.tv

import java.io.InputStream
import java.io.OutputStream
import java.security.MessageDigest

internal data class TvRelease(val code: Int, val sha256: String) {
    companion object {
        const val MAX_BYTES = 16 * 1024 * 1024
        private val format = Regex("([1-9][0-9]{0,9}) ([a-f0-9]{64})\\n?")

        fun parse(source: InputStream): TvRelease {
            val text = source.readLimited(80).toString(Charsets.US_ASCII)
            val fields = requireNotNull(format.matchEntire(text)).groupValues
            return TvRelease(fields[1].toInt().also { require(it <= 2100000000) }, fields[2])
        }

        private fun InputStream.readLimited(limit: Int): ByteArray {
            val buffer = ByteArray(limit + 1)
            var cursor = 0
            while (cursor <= limit) {
                val n = read(buffer, cursor, buffer.size - cursor)
                if (n == -1) return buffer.copyOf(cursor)
                cursor += n
            }
            error("Invalid release metadata")
        }
    }

    fun copyVerified(input: InputStream, output: OutputStream) {
        val hash = MessageDigest.getInstance("SHA-256")
        val block = ByteArray(32 * 1024)
        var size = 0
        while (true) {
            check(!Thread.currentThread().isInterrupted)
            val count = input.read(block)
            if (count < 0) break
            size += count
            require(size <= MAX_BYTES)
            hash.update(block, 0, count)
            output.write(block, 0, count)
        }
        require(size > 0 && hash.digest().joinToString("") { "%02x".format(it) } == sha256)
    }

    fun accepts(
        expectedId: String,
        installedCode: Long,
        installedKey: ByteArray,
        archiveId: String,
        archiveCode: Long,
        archiveKey: ByteArray,
    ): Boolean = archiveId == expectedId && archiveCode == code.toLong() &&
        archiveCode >= installedCode && installedKey.isNotEmpty() && installedKey.contentEquals(archiveKey)
}
