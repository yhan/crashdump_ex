#include "compressor.h"

#include <cmath>
#include <cstring>
#include <vector>

namespace sc::compress {

namespace {

uint64_t zigzag(int64_t v) {
    return (static_cast<uint64_t>(v) << 1) ^ static_cast<uint64_t>(v >> 63);
}

uint8_t* put_varint(uint8_t* p, uint64_t v) {
    while (v >= 0x80) {
        *p++ = static_cast<uint8_t>(v | 0x80);
        v >>= 7;
    }
    *p++ = static_cast<uint8_t>(v);
    return p;
}

} // namespace

size_t encode(const double* samples, size_t n, double scale, uint8_t* out) {
    uint8_t* p = out;

    uint32_t magic = kMagic;
    uint32_t count = static_cast<uint32_t>(n);
    std::memcpy(p, &magic, 4);
    std::memcpy(p + 4, &count, 4);
    std::memcpy(p + 8, &scale, 8);
    p += kHeaderSize;

    std::vector<int64_t> deltas(n);
    int64_t prev = 0;
    for (size_t i = 0; i < n; ++i) {
        int64_t q = std::llround(samples[i] * scale);
        deltas[i] = q - prev;
        prev = q;
    }

    size_t i = 0;
    while (i < n) {
        size_t run = 1;
        while (i + run < n && deltas[i + run] == deltas[i] && run < 255) {
            ++run;
        }
        p = put_varint(p, zigzag(deltas[i]));
        *p++ = static_cast<uint8_t>(run);
        i += run;
    }

    return static_cast<size_t>(p - out);
}

} // namespace sc::compress
