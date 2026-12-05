#pragma once

#include <cstddef>
#include <cstdint>

namespace sc::compress {

constexpr uint32_t kMagic = 0x315A4353; // "SCZ1"
constexpr size_t kHeaderSize = 16;      // magic(4) + count(4) + scale(8)

// Output buffer size needed by encode() for n samples.
// Sensor data is smooth, so a quantised delta fits in 3 varint bytes plus a
// 1-byte run length.
inline size_t max_encoded_size(size_t n) { return kHeaderSize + n * 4; }

// Delta + zigzag + varint + run-length encoding of quantised samples.
// Returns the number of bytes written to `out`.
size_t encode(const double* samples, size_t n, double scale, uint8_t* out);

} // namespace sc::compress
