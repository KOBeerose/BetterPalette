---
title: Calculator & Answers
order: 1
summary: Type a sum, an amount, a date or a colour into root search and the answer appears at the top, ready to copy.
---

# Calculator & Answers

There's no calculator mode to open: answers appear in root search as you type. Most of them show as a card, with what you typed on the left and the answer on the right.

On an answer, [[↵]] copies it and [[⌘↵]] pastes it into the app you were in.

![A currency card: 100 USD in Canadian dollars, with the ECB rate date](../images/calculator/currency.png)

## Maths

| Type | Answer |
|---|---|
| `2*(3+4)` | 14 |
| `2^10`, `7 × 6`, `84 ÷ 2` | Powers, and × ÷ as well as * / |
| `sqrt(2)`, `sin(30°)`, `log(1000)` | Functions and degrees |
| `pi * 2`, `tau`, `e` | Constants, inside a sum |
| `15% of 80` | 12 |
| `200 + 10%`, `200 - 10%` | 220, 180 |
| `25% off 399` | A discount card |
| `10 % 3` or `10 mod 3` | 1 (modulo) |
| `0xff + 1`, `0b1010 * 2` | Hex (`0x`), binary (`0b`) and octal (`0o`) numbers in a sum |

Functions: `sqrt`, `cbrt`, `sin`, `cos`, `tan`, `asin`, `acos`, `atan`, `sinh`, `cosh`, `tanh`, `asinh`, `acosh`, `atanh`, `ln`, `log` (base 10), `log2`, `exp`, `abs`, `round`, `floor`, `ceil`. Thousands commas like `1,250 * 3` are fine.

On Windows, when your region format writes decimals with a comma (French, German, Spanish…), so does the calculator: `1,5 + 2` gives 3,5, `1 000,5` (with a non-breaking space) is a thousand and a half, and `1.5` still works. The answer you copy has the comma too. Unit and currency conversions keep the point. The Mac doesn't do this yet.

On Windows, numbers can also be typed with your region's thousands separators (`1.234,5 * 2` in German, `1’234.5` in Swiss German, `1 234,5` in French), and the answer is shown with them (`2.469`, `1,234,567.5`). [[↵]] copies the answer as shown; **Copy Unformatted Answer** ([[Ctrl+Shift+↵]]) copies it without the separators. Where points separate thousands, `1.234` is one thousand two hundred and thirty-four, but `1.5` is still one and a half. Switch it off in **Settings → General → Thousands separators in answers**.

The calculator only answers when what you typed is clearly maths, so searches like `42`, `2fa` or `e` stay searches.

[[↵]] copies the answer and [[⌘↵|Ctrl+↵]] pastes it. [[⌘⇧C|Ctrl+Shift+C]] (**Copy Question and Answer**) copies both, as `2*(3+4) = 14`, on sums, conversions and the other answer cards.

## Number bases and Unix time

| Type | Answer |
|---|---|
| `255 in hex`, `10 to binary`, `64 as octal` | 0xFF, 0b1010, 0o100 (binary in groups of four) |
| `0xff`, `0b1010` | The number in decimal, and in the other base |
| `0xff in decimal`, `2^16 - 1 in hex` | From any base, or from a sum (whole numbers only) |
| `1700000000` | 2023-11-14 22:13:20 UTC (10 digits are seconds, 13 are milliseconds) |
| `0 to date` | Any timestamp, written out |
| `2023-11-14 to unix`, `2023-11-14 22:13 in unix` | A date (and time, UTC) as a Unix timestamp |
| `now in unix`, `unix time` | The current timestamp |

Timestamps are shown in UTC. A bare number only counts as a timestamp between 2001 and 2100, so phone numbers and order numbers stay searches.

## Currency

| Type | Answer |
|---|---|
| `100 usd` | 100 US dollars in your default currency |
| `$20 to eur`, `€50 in gbp` | Between two currencies |
| `1.5k usd in eur`, `$2m` | With a k or m multiplier |
| `₹21,374 to cad`, `21,374₹ to usd` | A symbol before or after the number: `₹` `₺` `₩` `₱` `₪` `฿` `zł` `R$` `HK$` `S$` `Rs.` and more |
| `208409 turkey to italy`, `500 cad to us` | A country stands for its currency once you name a target |

Rates are the European Central Bank's daily reference rates. They're downloaded once a day, cached, and work offline; the card shows the rate date. The default currency is CAD; change it in **Settings → General → Search → Default currency**. `$` always means US dollars; write `c$` or `ca$` for Canadian dollars. Indian digit groups work too (`₹1,00,000`). A country name alone (`3 italy`) stays a search, so it only converts in a "… to …" query.

### Crypto prices (Windows)

With **Settings → General → Crypto prices in the calculator** on, `0.5 btc to usd`, `100 eur in eth` and `1 sol` work like currencies, for BTC, ETH, SOL, XRP, BNB, ADA, LTC, DOT, TRX and XLM (by their tickers). Coin amounts keep four significant digits (`0.001852 BTC`), and the card says CoinGecko. It's off by default, and until you switch it on nothing is asked. On, BetterPalette asks CoinGecko's free public price service (`api.coingecko.com`, no account) for these coins' euro prices at most once an hour, keeps the last answer for offline use, and converts through the ECB rates. The request names only the coins and the euro.

### Stock quotes (Windows)

Type `$` and a ticker, `$nvda`, and the Stocks view opens on it, as cashtags do on X: the matches on the left, and on the right the price, its change, a chart and Information (previous close, the day's and the year's range, volume). A company's name works too: `$nvidia`, or `stock nvidia` (`stock` is the view's keyword), and so do funds and indices (`s&p 500`). [[Tab]] and [[⇧Tab|Shift+Tab]] step through 1D, 5D, 1M, 6M, YTD, 1Y, 5Y and Max, or click a range under the chart; point at the line for that moment's price. [[↩|Enter]] opens the quote on Yahoo Finance, [[⌘↩|Ctrl+Enter]] copies the price and [[⇧↩|Shift+Enter]] the ticker.

In root search, `nvidia stock`, `aapl stock price` or `tesla shares` shows the price and today's change as a card; [[↩|Enter]] opens the chart. `$100` is still dollars.

Prices come from Yahoo Finance's public pages (no account). Only the name or ticker you typed is sent, once you pause typing, and answers stay in memory for a few minutes, never on disk. Turn it off in **Settings → General → Stock quotes**; off, nothing is asked.

## Units

Type an amount, a unit, and optionally `to`, `in`, `as` or `=` and a target: `5 km to mi`, `72 f to c`, `3 cups in ml`, `500 GB to GiB`. With no target, you get the usual conversions for that unit. `pt` on its own is a pint; write `points` for type sizes.

| Kind | Units |
|---|---|
| Length | mm, cm, m, km, in, ft, yd, mi, nautical miles |
| Mass | mg, g, kg, tonnes, oz, lb, stone |
| Volume | ml, cl, dl, l, m³, tsp, tbsp, fl oz, cup, pint, quart, gallon (US) |
| Temperature | °C, °F, K |
| Area | m², km², ft², mi², acres, hectares |
| Speed | m/s, km/h, mph, knots |
| Data | bits to terabytes, decimal (KB, MB) and binary (KiB, MiB) |
| Time | ms, s, min, h, days, weeks |
| Typography | px, points, picas, rem (CSS's 96 px per inch and 16 px per rem: `12 points in px`, `24px to rem`) |

![5 km in miles](../images/calculator/units.png)

## Dates

| Type | Answer |
|---|---|
| `days until 25 dec`, `days since 1 jan 2026` | A number of days |
| `days left to 24 nov 2027`, `how many days remaining until friday?`, `days to 24nov2027` | The same, asked the way you'd say it, spaces or not |
| `weeks until 25 dec`, `months left to 24 nov 2027`, `years since 1 jan 2000` | The answer in the unit you asked for: 2.9 weeks, 11.6 months, 26.9 years |
| `time left to 24 dec 2027`, `how long until 5 dec 2028` | Years, months and days: 1 year 19 days, 2 years (the card also gives the number of days) |
| `days between 1 mar and 30 jun` | The days in between |
| `friday + 10 days`, `today + 3 weeks`, `25 dec - 2 weeks` | A date |
| `in 45 days`, `3 weeks ago` | A date |
| `workdays until 25 dec`, `business days between 1 mar and 30 jun` | Monday-to-Friday days (holidays aren't known; Friday to Monday is one) |
| `today + 10 workdays`, `in 5 working days` | A date, skipping weekends |

Dates can be written the way you'd say them: `25 dec`, `next friday`, `march 3 2027`.

![Days until Christmas](../images/calculator/date.png)

## Time zones

| Type | Answer |
|---|---|
| `time in tokyo`, `tokyo time`, `time in pst` | The time there now |
| `3pm paris in tokyo`, `9:30 in london` | A time converted between zones |
| `paris vs tokyo`, `diff new york paris` | The difference between two places |

![The time in Tokyo](../images/calculator/time.png)

## Colours

Type a colour as `#ff8800`, `#f80`, `rgb(255 136 0)` or `hsl(32, 100%, 50%)`. You get a swatch and one row per format to copy: HEX, RGB, HSL, SwiftUI, AppKit and a CSS variable.

To get a colour from the screen, run **Pick Color**. It uses macOS's own loupe and needs no Screen Recording permission.

![Every format of #ff8800](../images/calculator/colour.png)

## Translation

Type `hello in french`, `translate merci to english` or `tr bonjour`. A card shows the original and the translation.

- On macOS 26, translation runs on the Mac with Apple's Translation framework. Download languages in **System Settings → General → Language & Region → Translation Languages**.
- Otherwise it uses your AI provider (see [AI](../ai/ai.md)). With neither, the card tells you what's missing.

## Calculator History

**Calculator History** lists the last 100 answers you actually used (copied or pasted), newest first. Search it like any list.

> **Tip:** No card means the text wasn't read as maths, a conversion or a date. The fallbacks at the bottom of the list (Search Files, Ask AI, the web) still work, so [[⇥]] hands the question to AI.
