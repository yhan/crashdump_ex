#include "session.h"

#include <cmath>
#include <cstdlib>
#include <stdexcept>

#include "compressor.h"
#include "stats.h"

namespace sc {

namespace {
constexpr size_t kRingCapacity = 4096;
constexpr double kQuantScale = 100.0;
} // namespace

Session::Session(const sc_session_config& cfg)
    : sensor_count_(cfg.sensor_count),
      alert_threshold_(cfg.alert_threshold),
      compression_enabled_(cfg.enable_compression != 0),
      filter_spec_(cfg.filter_spec ? cfg.filter_spec : "lowpass(1)"),
      ring_(kRingCapacity) {
    if (sensor_count_ <= 0 || sensor_count_ > 4096) {
        throw std::invalid_argument("sensor_count out of range");
    }
    if (cfg.window_size <= 0) {
        throw std::invalid_argument("window_size must be positive");
    }

    filters_.reserve(sensor_count_);
    windows_.reserve(sensor_count_);
    for (int32_t i = 0; i < sensor_count_; ++i) {
        FilterPtr f = FilterSpecParser(filter_spec_).parse();
        if (!f) {
            throw std::invalid_argument("unknown filter in spec: " + filter_spec_);
        }
        filters_.push_back(std::move(f));
        windows_.emplace_back(static_cast<size_t>(cfg.window_size));
    }
}

Session::~Session() {
    magic = kDeadMagic;
    dispatcher_.stop();
}

void Session::push(const sc_reading* readings, int32_t count) {
    ring_.push_all(readings, static_cast<size_t>(count));
}

void Session::process_batch(sc_batch_stats* out) {
    std::lock_guard<std::mutex> lock(process_mutex_);

    scratch_.clear();
    ring_.drain(scratch_);

    RunningStats st;
    int32_t alerts = 0;
    for (const sc_reading& r : scratch_) {
        double y = filters_[r.sensor_id]->apply(r.value);
        windows_[r.sensor_id].push(y);
        st.add(y);
        if (std::fabs(y) > alert_threshold_) {
            ++alerts;
            dispatcher_.enqueue(r.sensor_id, y, "threshold exceeded");
        }
    }

    ++batches_processed_;
    readings_processed_ += scratch_.size();

    if (out) {
        out->count = static_cast<int32_t>(st.count());
        out->min = st.min();
        out->max = st.max();
        out->mean = st.mean();
        out->stddev = st.stddev();
        out->alerts = alerts;
    }
}

sc_status Session::compress_window(int32_t sensor_id, uint8_t** out_buffer, int32_t* out_length) {
    if (!compression_enabled_ || sensor_id < 0 || sensor_id >= sensor_count_ || !out_buffer || !out_length) {
        return SC_E_INVALIDARG;
    }

    std::vector<double> samples;
    {
        std::lock_guard<std::mutex> lock(process_mutex_);
        const SensorWindow& w = windows_[sensor_id];
        samples.resize(w.size());
        w.copy_to(samples.data());
    }

    auto* buffer = static_cast<uint8_t*>(std::malloc(compress::max_encoded_size(samples.size())));
    if (!buffer) {
        return SC_E_INTERNAL;
    }
    size_t written = compress::encode(samples.data(), samples.size(), kQuantScale, buffer);

    *out_buffer = buffer;
    *out_length = static_cast<int32_t>(written);
    return SC_OK;
}

} // namespace sc
