#pragma once

#include <cstdint>
#include <mutex>
#include <string>
#include <vector>

#include "alert_dispatcher.h"
#include "filters.h"
#include "ring_buffer.h"
#include "signalcore.h"

namespace sc {

class SensorWindow {
public:
    explicit SensorWindow(size_t capacity) : data_(capacity ? capacity : 1) {}

    void push(double v) {
        data_[(head_ + count_) % data_.size()] = v;
        if (count_ < data_.size()) {
            ++count_;
        } else {
            head_ = (head_ + 1) % data_.size();
        }
    }

    // Copies samples oldest-first; returns the number copied.
    size_t copy_to(double* out) const {
        for (size_t i = 0; i < count_; ++i) {
            out[i] = data_[(head_ + i) % data_.size()];
        }
        return count_;
    }

    size_t size() const { return count_; }

private:
    std::vector<double> data_;
    size_t head_ = 0;
    size_t count_ = 0;
};

class Session {
public:
    static constexpr uint32_t kMagic = 0x53534353;     // "SCSS"
    static constexpr uint32_t kDeadMagic = 0xDEADC0DE;

    explicit Session(const sc_session_config& cfg);
    ~Session();

    Session(const Session&) = delete;
    Session& operator=(const Session&) = delete;

    void push(const sc_reading* readings, int32_t count);
    void process_batch(sc_batch_stats* out);
    sc_status compress_window(int32_t sensor_id, uint8_t** out_buffer, int32_t* out_length);

    AlertDispatcher& dispatcher() { return dispatcher_; }

    uint32_t magic = kMagic;

private:
    int32_t sensor_count_;
    double alert_threshold_;
    bool compression_enabled_;
    std::string filter_spec_;

    std::vector<FilterPtr> filters_;      // one per sensor
    std::vector<SensorWindow> windows_;   // one per sensor
    RingBuffer<sc_reading> ring_;
    std::vector<sc_reading> scratch_;
    std::mutex process_mutex_;
    uint64_t batches_processed_ = 0;
    uint64_t readings_processed_ = 0;

    AlertDispatcher dispatcher_;
};

} // namespace sc
