#pragma once

#include <windows.h>

#include <atomic>
#include <cstdint>
#include <deque>
#include <thread>

#include "signalcore.h"

namespace sc {

struct Alert {
    int32_t sensor_id;
    double value;
    char message[64];
};

// Queues alerts produced by batch processing and delivers them to the host
// callback from a dedicated background thread.
class AlertDispatcher {
public:
    AlertDispatcher();
    ~AlertDispatcher();

    AlertDispatcher(const AlertDispatcher&) = delete;
    AlertDispatcher& operator=(const AlertDispatcher&) = delete;

    void set_callback(sc_alert_callback cb, void* user);
    void enqueue(int32_t sensor_id, double value, const char* message);
    void start();
    void stop();
    void flush();

    uint64_t delivered() const { return delivered_.load(); }

private:
    void thread_main();
    void deliver_locked();

    CRITICAL_SECTION cs_;
    std::deque<Alert> queue_;
    sc_alert_callback callback_ = nullptr;
    void* user_ = nullptr;
    std::thread thread_;
    std::atomic<bool> stop_{false};
    std::atomic<uint64_t> delivered_{0};
};

} // namespace sc
