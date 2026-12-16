// Metro-style watch — starter firmware (NOT compile-tested, see README)
// Board:   Seeed Studio XIAO ESP32C3  (Arduino core "esp32" by Espressif, 3.x)
// Libs:    "GFX Library for Arduino" (moononournation), "Adafruit NeoPixel"
//
// Dial with hands + gas-mask filter timer ring + status LED, like in the game.
//   Button 1 (top):    short = new filter (timer restarts)
//   Button 2 (bottom): short = LED on/off, hold 2 s = sync time over Wi-Fi
//   Screen sleeps after SLEEP_MS, any button wakes it.

#include <WiFi.h>
#include <time.h>
#include <Arduino_GFX_Library.h>
#include <Adafruit_NeoPixel.h>
#include "esp_sleep.h"
#include "driver/gpio.h"

// ---------- user settings ----------
const char *WIFI_SSID = "";            // fill in to get time from the internet
const char *WIFI_PASS = "";
const char *TZ_INFO   = "MSK-3";       // Moscow; POSIX TZ string
const uint32_t FILTER_SEC = 5 * 60;    // one filter lasts 5 minutes
const uint32_t SLEEP_MS   = 20000;     // screen timeout

// ---------- pins (XIAO ESP32C3) ----------
#define PIN_BAT   2   // D0  battery divider 220k/220k
#define PIN_BTN1  3   // D1  button to GND (wake-capable)
#define PIN_BTN2  4   // D2  button to GND (wake-capable)
#define PIN_DC    5   // D3
#define PIN_CS    6   // D4
#define PIN_RST   7   // D5
#define PIN_SCK   8   // D8
#define PIN_MOSI 10   // D10
#define PIN_BL   21   // D6  backlight
#define PIN_LED  20   // D7  WS2812B DIN

Arduino_DataBus *bus = new Arduino_ESP32SPI(PIN_DC, PIN_CS, PIN_SCK, PIN_MOSI, GFX_NOT_DEFINED);
Arduino_GFX *panel   = new Arduino_GC9A01(bus, PIN_RST, 0 /*rotation*/, true /*IPS*/);
Arduino_Canvas *gfx  = new Arduino_Canvas(240, 240, panel);
Adafruit_NeoPixel led(1, PIN_LED, NEO_GRB + NEO_KHZ800);

static inline uint16_t rgb(uint8_t r, uint8_t g, uint8_t b) {
  return ((r & 0xF8) << 8) | ((g & 0xFC) << 3) | (b >> 3);
}
const uint16_t C_BG    = rgb(18, 20, 14);
const uint16_t C_DIAL  = rgb(196, 182, 140);   // old phosphor / brass
const uint16_t C_HAND  = rgb(235, 225, 190);
const uint16_t C_SEC   = rgb(200, 40, 30);
const uint16_t C_DIM   = rgb(70, 66, 50);

uint32_t filterStart = 0;      // millis() when the current filter was fitted
uint32_t lastInput   = 0;
bool     ledEnabled  = true;

// ---------------------------------------------------------------------
void hand(float angDeg, int len, int width, uint16_t c) {
  float a = (angDeg - 90) * DEG_TO_RAD;
  int x = 120 + cosf(a) * len, y = 120 + sinf(a) * len;
  for (int w = -width / 2; w <= width / 2; w++) {
    int ox = -sinf(a) * w, oy = cosf(a) * w;
    gfx->drawLine(120 + ox, 120 + oy, x + ox, y + oy, c);
  }
}

uint32_t filterLeft() {
  uint32_t used = (millis() - filterStart) / 1000;
  return used >= FILTER_SEC ? 0 : FILTER_SEC - used;
}

int batteryPercent() {
  uint32_t mv = 0;
  for (int i = 0; i < 8; i++) mv += analogReadMilliVolts(PIN_BAT);
  mv = mv / 8 * 2;                               // divider 1:2
  int p = (int)(mv - 3300) * 100 / (4150 - 3300);
  return constrain(p, 0, 100);
}

void drawFace() {
  time_t now = time(nullptr);
  struct tm t;
  localtime_r(&now, &t);

  gfx->fillScreen(C_BG);

  // filter ring: full = green, empty = red
  uint32_t left = filterLeft();
  float frac = (float)left / FILTER_SEC;
  uint16_t ring = frac > 0.5 ? rgb(90, 200, 90) : frac > 0.2 ? rgb(230, 190, 40) : rgb(230, 50, 30);
  gfx->fillArc(120, 120, 119, 112, -90, 270, C_DIM);
  if (left > 0) gfx->fillArc(120, 120, 119, 112, -90, -90 + 360 * frac, ring);

  // ticks
  for (int i = 0; i < 60; i++) {
    float a = (i * 6 - 90) * DEG_TO_RAD;
    int r0 = (i % 5 == 0) ? 92 : 100;
    gfx->drawLine(120 + cosf(a) * r0, 120 + sinf(a) * r0,
                  120 + cosf(a) * 106, 120 + sinf(a) * 106, (i % 5 == 0) ? C_DIAL : C_DIM);
  }
  gfx->setTextColor(C_DIAL);
  gfx->setTextSize(2);
  gfx->setCursor(108, 30);  gfx->print("12");
  gfx->setCursor(196, 113); gfx->print("3");
  gfx->setCursor(114, 196); gfx->print("6");
  gfx->setCursor(32, 113);  gfx->print("9");

  // filter time + battery
  char buf[16];
  snprintf(buf, sizeof(buf), "%lu:%02lu", (unsigned long)(left / 60), (unsigned long)(left % 60));
  gfx->setTextColor(ring);
  gfx->setTextSize(2);
  gfx->setCursor(120 - strlen(buf) * 6, 150);
  gfx->print(buf);
  gfx->setTextSize(1);
  gfx->setTextColor(C_DIM);
  snprintf(buf, sizeof(buf), "BAT %d%%", batteryPercent());
  gfx->setCursor(120 - strlen(buf) * 3, 74);
  gfx->print(buf);

  // hands
  hand((t.tm_hour % 12) * 30 + t.tm_min * 0.5f, 52, 5, C_HAND);
  hand(t.tm_min * 6 + t.tm_sec * 0.1f, 80, 3, C_HAND);
  hand(t.tm_sec * 6, 88, 1, C_SEC);
  gfx->fillCircle(120, 120, 5, C_SEC);

  gfx->flush();
}

void updateLed() {
  if (!ledEnabled) { led.clear(); led.show(); return; }
  float frac = (float)filterLeft() / FILTER_SEC;
  bool blink = (millis() / 400) % 2;
  if (frac > 0.5)      led.setPixelColor(0, led.Color(0, 20, 60));     // calm blue
  else if (frac > 0.2) led.setPixelColor(0, led.Color(60, 40, 0));     // amber
  else                 led.setPixelColor(0, blink ? led.Color(90, 0, 0) : 0);
  led.show();
}

void syncTime() {
  if (strlen(WIFI_SSID) == 0) return;
  gfx->fillScreen(C_BG);
  gfx->setTextColor(C_DIAL); gfx->setTextSize(2);
  gfx->setCursor(60, 112); gfx->print("SYNC...");
  gfx->flush();
  WiFi.mode(WIFI_STA);
  WiFi.begin(WIFI_SSID, WIFI_PASS);
  for (int i = 0; i < 40 && WiFi.status() != WL_CONNECTED; i++) delay(250);
  if (WiFi.status() == WL_CONNECTED) {
    configTzTime(TZ_INFO, "pool.ntp.org", "time.google.com");
    struct tm t;
    getLocalTime(&t, 8000);
  }
  WiFi.disconnect(true);
  WiFi.mode(WIFI_OFF);
}

void sleepUntilButton() {
  led.clear(); led.show();
  digitalWrite(PIN_BL, LOW);
  panel->displayOff();
  gpio_wakeup_enable((gpio_num_t)PIN_BTN1, GPIO_INTR_LOW_LEVEL);
  gpio_wakeup_enable((gpio_num_t)PIN_BTN2, GPIO_INTR_LOW_LEVEL);
  esp_sleep_enable_gpio_wakeup();
  esp_sleep_enable_timer_wakeup(1000000ULL);   // wake every second while the filter LED must blink
  while (true) {
    esp_light_sleep_start();
    if (digitalRead(PIN_BTN1) == LOW || digitalRead(PIN_BTN2) == LOW) break;
    if (ledEnabled && filterLeft() > 0 && (float)filterLeft() / FILTER_SEC <= 0.2f) {
      led.setPixelColor(0, led.Color(90, 0, 0)); led.show(); delay(60); led.clear(); led.show();
    }
  }
  panel->displayOn();
  digitalWrite(PIN_BL, HIGH);
  while (digitalRead(PIN_BTN1) == LOW || digitalRead(PIN_BTN2) == LOW) delay(10);  // swallow the wake press
  lastInput = millis();
}

void setup() {
  pinMode(PIN_BTN1, INPUT_PULLUP);
  pinMode(PIN_BTN2, INPUT_PULLUP);
  pinMode(PIN_BL, OUTPUT);
  digitalWrite(PIN_BL, HIGH);
  analogReadResolution(12);
  led.begin(); led.clear(); led.show();
  gfx->begin();
  setenv("TZ", TZ_INFO, 1); tzset();
  syncTime();
  filterStart = millis();
  lastInput = millis();
}

void loop() {
  static uint32_t b2Down = 0;
  if (digitalRead(PIN_BTN1) == LOW) {
    filterStart = millis();
    lastInput = millis();
    while (digitalRead(PIN_BTN1) == LOW) delay(10);
  }
  if (digitalRead(PIN_BTN2) == LOW) {
    if (!b2Down) b2Down = millis();
    if (millis() - b2Down > 2000) {
      syncTime();
      while (digitalRead(PIN_BTN2) == LOW) delay(10);
      b2Down = 0;
    }
    lastInput = millis();
  } else if (b2Down) {
    ledEnabled = !ledEnabled;
    b2Down = 0;
  }

  drawFace();
  updateLed();
  if (millis() - lastInput > SLEEP_MS) sleepUntilButton();
  delay(100);
}
