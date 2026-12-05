#include "alert_dispatcher.h"

#include <cstring>

namespace sc {

AlertDispatcher::AlertDispatcher() {
    InitializeCriticalSection(&cs_);
}

AlertDispatcher::~AlertDispatcher() {
    stop();
    DeleteCriticalSection(&cs_);
}

void AlertDispatcher::set_callback(sc_alert_callback cb, void* user) {
    EnterCriticalSection(&cs_);
    callback_ = cb;
    user_ = user;
    LeaveCriticalSection(&cs_);
}

void AlertDispatcher::enqueue(int32_t sensor_id, double value, const char* message) {
    Alert a{};
    a.sensor_id = sensor_id;
    a.value = value;
    strncpy_s(a.message, message, _TRUNCATE);

    EnterCriticalSection(&cs_);
    if (queue_.size() < 100000) {
        queue_.push_back(a);
    }
    LeaveCriticalSection(&cs_);
}

void AlertDispatcher::start() {
    if (thread_.joinable()) {
        return;
    }
    stop_ = false;
    thread_ = std::thread([this] { thread_main(); });
}

void AlertDispatcher::stop() {
    stop_ = true;
    if (thread_.joinable()) {
        thread_.join();
    }
}

void AlertDispatcher::flush() {
    EnterCriticalSection(&cs_);
    deliver_locked();
    LeaveCriticalSection(&cs_);
}

void AlertDispatcher::thread_main() {
    SetThreadDescription(GetCurrentThread(), L"sc-alert-dispatcher");
    while (!stop_) {
        EnterCriticalSection(&cs_);
        deliver_locked();
        LeaveCriticalSection(&cs_);
        Sleep(2);
    }
}

// Caller holds cs_. Delivering under the lock keeps alerts strictly ordered
// even when flush() and the dispatcher thread race.
void AlertDispatcher::deliver_locked() {
    while (!queue_.empty()) {
        Alert a = queue_.front();
        queue_.pop_front();
        if (callback_) {
            callback_(a.sensor_id, a.value, a.message, user_);
            ++delivered_;
        }
    }
}

} // namespace sc
