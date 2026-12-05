#include "filters.h"

#include <cctype>
#include <stdexcept>
#include <string>

namespace sc {

// ---------------------------------------------------------------- filters

double LowPassFilter::apply(double x) {
    if (!primed_) {
        y_ = x;
        primed_ = true;
    } else {
        y_ += alpha_ * (x - y_);
    }
    return y_;
}

double HighPassFilter::apply(double x) {
    if (!primed_) {
        prev_x_ = x;
        prev_y_ = 0;
        primed_ = true;
        return 0;
    }
    double y = alpha_ * (prev_y_ + x - prev_x_);
    prev_x_ = x;
    prev_y_ = y;
    return y;
}

double MovingAverageFilter::apply(double x) {
    if (count_ == buf_.size()) {
        sum_ -= buf_[idx_];
    } else {
        ++count_;
    }
    buf_[idx_] = x;
    sum_ += x;
    idx_ = (idx_ + 1) % buf_.size();
    return sum_ / static_cast<double>(count_);
}

void MovingAverageFilter::reset() {
    std::fill(buf_.begin(), buf_.end(), 0.0);
    idx_ = count_ = 0;
    sum_ = 0;
}

double ChainFilter::apply(double x) {
    for (auto& stage : stages_) {
        x = stage->apply(x);
    }
    return x;
}

void ChainFilter::reset() {
    for (auto& stage : stages_) {
        stage->reset();
    }
}

FilterPtr make_filter(std::string_view name, const std::vector<double>& args, std::vector<FilterPtr> children) {
    auto need = [&](size_t n) {
        if (args.size() != n) {
            throw std::invalid_argument(std::string(name) + ": expected " + std::to_string(n) + " numeric argument(s)");
        }
    };

    if (name == "lowpass") {
        need(1);
        return std::make_unique<LowPassFilter>(args[0]);
    }
    if (name == "highpass") {
        need(1);
        return std::make_unique<HighPassFilter>(args[0]);
    }
    if (name == "movavg") {
        need(1);
        return std::make_unique<MovingAverageFilter>(static_cast<size_t>(args[0]));
    }
    if (name == "chain") {
        if (children.empty()) {
            throw std::invalid_argument("chain: needs at least one stage");
        }
        return std::make_unique<ChainFilter>(std::move(children));
    }
    return nullptr;
}

// ---------------------------------------------------------------- parser

FilterPtr FilterSpecParser::parse() {
    skip_ws();
    FilterPtr f = parse_filter();
    skip_ws();
    if (pos_ != src_.size()) {
        throw std::invalid_argument("unexpected trailing characters in filter spec");
    }
    return f;
}

FilterPtr FilterSpecParser::parse_filter() {
    char ident[64] = {};
    read_ident(ident, sizeof(ident));
    expect('(');

    std::vector<double> numbers;
    std::vector<FilterPtr> children;

    skip_ws();
    if (peek() != ')') {
        for (;;) {
            skip_ws();
            char c = peek();
            if (std::isdigit(static_cast<unsigned char>(c)) || c == '-' || c == '+' || c == '.') {
                numbers.push_back(parse_number());
            } else {
                children.push_back(parse_filter());
            }
            skip_ws();
            if (peek() == ',') {
                ++pos_;
                continue;
            }
            break;
        }
    }
    expect(')');

    return make_filter(ident, numbers, std::move(children));
}

double FilterSpecParser::parse_number() {
    size_t start = pos_;
    while (pos_ < src_.size()) {
        char c = src_[pos_];
        if (std::isdigit(static_cast<unsigned char>(c)) || c == '.' || c == 'e' || c == 'E' || c == '-' || c == '+') {
            ++pos_;
        } else {
            break;
        }
    }
    std::string token(src_.substr(start, pos_ - start));
    size_t used = 0;
    double v = std::stod(token, &used);
    if (used != token.size()) {
        throw std::invalid_argument("malformed number '" + token + "'");
    }
    return v;
}

void FilterSpecParser::read_ident(char* out, size_t cap) {
    skip_ws();
    size_t n = 0;
    while (pos_ < src_.size() && (std::isalnum(static_cast<unsigned char>(src_[pos_])) || src_[pos_] == '_')) {
        if (n + 1 < cap) {
            out[n++] = src_[pos_];
        }
        ++pos_;
    }
    out[n] = '\0';
    if (n == 0) {
        throw std::invalid_argument("expected filter name at offset " + std::to_string(pos_));
    }
}

void FilterSpecParser::expect(char c) {
    skip_ws();
    if (peek() != c) {
        throw std::invalid_argument(std::string("expected '") + c + "' at offset " + std::to_string(pos_));
    }
    ++pos_;
}

void FilterSpecParser::skip_ws() {
    while (pos_ < src_.size() && std::isspace(static_cast<unsigned char>(src_[pos_]))) {
        ++pos_;
    }
}

} // namespace sc
