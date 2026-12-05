#pragma once

#include <intrin.h>

#include <mutex>
#include <vector>

namespace sc {

// Bounded multi-producer / single-consumer queue.
template <typename T>
class RingBuffer {
public:
    explicit RingBuffer(size_t capacity) : buf_(capacity ? capacity : 1) {}

    // Copies all items in. When the ring is full the producer waits for the
    // consumer to make room; batches are drained every few milliseconds so the
    // wait is expected to be very short.
    void push_all(const T* items, size_t n) {
        size_t done = 0;
        while (done < n) {
            {
                std::lock_guard<std::mutex> lock(mu_);
                while (done < n && size_ < buf_.size()) {
                    buf_[(head_ + size_) % buf_.size()] = items[done++];
                    ++size_;
                }
            }
            if (done < n) {
                _mm_pause();
            }
        }
    }

    size_t drain(std::vector<T>& out) {
        std::lock_guard<std::mutex> lock(mu_);
        size_t n = size_;
        out.reserve(out.size() + n);
        while (size_ > 0) {
            out.push_back(buf_[head_]);
            head_ = (head_ + 1) % buf_.size();
            --size_;
        }
        return n;
    }

    size_t size() const {
        std::lock_guard<std::mutex> lock(mu_);
        return size_;
    }

    size_t capacity() const { return buf_.size(); }

private:
    std::vector<T> buf_;
    size_t head_ = 0;
    size_t size_ = 0;
    mutable std::mutex mu_;
};

} // namespace sc
