#pragma once

#include <memory>
#include <string_view>
#include <vector>

namespace sc {

class IFilter {
public:
    virtual ~IFilter() = default;
    virtual double apply(double x) = 0;
    virtual void reset() = 0;
    virtual const char* name() const = 0;
};

using FilterPtr = std::unique_ptr<IFilter>;

// Exponential moving average.
class LowPassFilter final : public IFilter {
public:
    explicit LowPassFilter(double alpha) : alpha_(alpha) {}
    double apply(double x) override;
    void reset() override { primed_ = false; y_ = 0; }
    const char* name() const override { return "lowpass"; }

private:
    double alpha_;
    double y_ = 0;
    bool primed_ = false;
};

// First-order high-pass (removes DC drift).
class HighPassFilter final : public IFilter {
public:
    explicit HighPassFilter(double alpha) : alpha_(alpha) {}
    double apply(double x) override;
    void reset() override { primed_ = false; prev_x_ = prev_y_ = 0; }
    const char* name() const override { return "highpass"; }

private:
    double alpha_;
    double prev_x_ = 0;
    double prev_y_ = 0;
    bool primed_ = false;
};

class MovingAverageFilter final : public IFilter {
public:
    explicit MovingAverageFilter(size_t n) : buf_(n ? n : 1) {}
    double apply(double x) override;
    void reset() override;
    const char* name() const override { return "movavg"; }

private:
    std::vector<double> buf_;
    size_t idx_ = 0;
    size_t count_ = 0;
    double sum_ = 0;
};

class ChainFilter final : public IFilter {
public:
    explicit ChainFilter(std::vector<FilterPtr> stages) : stages_(std::move(stages)) {}
    double apply(double x) override;
    void reset() override;
    const char* name() const override { return "chain"; }
    size_t stage_count() const { return stages_.size(); }

private:
    std::vector<FilterPtr> stages_;
};

// Parses filter specs such as:
//     lowpass(0.2)
//     chain(highpass(0.01), movavg(8), lowpass(0.3))
// Throws std::invalid_argument on syntax errors.
class FilterSpecParser {
public:
    explicit FilterSpecParser(std::string_view spec) : src_(spec) {}
    FilterPtr parse();

private:
    FilterPtr parse_filter();
    double parse_number();
    void read_ident(char* out, size_t cap);
    void expect(char c);
    void skip_ws();
    char peek() const { return pos_ < src_.size() ? src_[pos_] : '\0'; }

    std::string_view src_;
    size_t pos_ = 0;
};

// Returns nullptr when the filter name is not known.
FilterPtr make_filter(std::string_view name, const std::vector<double>& args, std::vector<FilterPtr> children);

} // namespace sc
