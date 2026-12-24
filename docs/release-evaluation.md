# Would you ship this threshold change?

[繁體中文](#繁體中文) · [English overview](../README.md)

**Keep 0.62 for now.** Lowering the threshold to 0.50 recovered 14 direct answers on development questions. None of the 24 in-scope paraphrases got a direct answer. Before tuning again, collect independently labeled questions for each language, reserve a blind holdout and agree on the cost of a wrong answer versus a fallback.

## Inspect three decisions

| ID | What the assistant saw | What to investigate |
|---|---|---|
| challenge-003 | The Chinese delivery-fee question ranked `shipping.fees` first. Confidence 0.319 was below even the 0.35 suggestion threshold. | Check the score distribution for paraphrases. Lowering the direct threshold to 0.50 cannot help this case. |
| challenge-011 | “How much extra do you charge to send the parcel to my home?” ranked `orders.track` above `shipping.fees`. The margin was only 0.009. | Investigate ranking before changing routing. Fallback avoided a wrong direct answer. |
| dev-001 | Registration ranked first with confidence 0.573 and margin 0.838. | Moving from 0.62 to 0.50 turned a suggestion into a correct answer without changing retrieval. |

## Reproduce from the repository root

```sh
dotnet run --project tools/FaqBot.Evaluator -- --compare
dotnet run --project tools/FaqBot.Evaluator -- --compare --candidate 0.75
dotnet run --project tools/FaqBot.Evaluator -- --compare --candidate 0.50
```

Each command evaluates all three settings. Only the selected threshold (default 0.62) determines the process exit code, taking the more severe verdict across the two sets. The second command intentionally exits 1 on this revision. Open the printed directory for a bilingual report (`index.html`), counts and changes (`summary.md`) and raw predictions with the engine assembly hash (`results.json`). A language filter changes displayed counts. Verdicts apply to complete sets.

| Priority | Verdict | Meaning | Exit |
|---|---|---|---:|
| 1 | HOLD | A new incorrect or out-of-scope direct answer, loss of all correct answers or a new collapse to fallback | 1 |
| 2 | REGRESSION | Fewer correct direct answers without fewer errors | 1 |
| 3 | REVIEW | Correct answers and errors both decrease, or a top match, correct answer or suggestion is lost, or a new out-of-scope suggestion appears | 3 |
| 4 | NO_REGRESSION | Top FAQ or route changed without a flag | 0 |
| 5 | UNCHANGED | Same top FAQ and route per ID. Scores can still move. | 0 |

Invalid input, missing output or a failed control returns 2 without a verdict. The [policy](../tools/FaqBot.Evaluator/ReleasePolicy.cs) checks individual IDs for new mistakes even when aggregate errors stay flat. Separate copies of development predictions simulate all fallback and one out-of-scope direct answer. Both must trigger HOLD and return to UNCHANGED on restoration. Neither counts toward the benchmark.

For custom datasets the existing single-set command checks top-1 accuracy and out-of-scope fallback. Add `--require-routing` to also reject an all-fallback in-scope set or any out-of-scope direct answer. This mode has no reference comparison.

## Reference and limits

The [reference predictions](../tools/FaqBot.Evaluator/fixtures/baseline.jsonl) came from [acbfe2a](https://github.com/Marc-YULIN/multilingual-faq-bot/commit/acbfe2a7f126bd989789c9e751f7797b90218a6f) using the seed engine and explicit locale, in nonblank line order. Each language contributes 20 in-scope plus two outside questions to [development](../data/eval.jsonl), and six plus two to the [AI-written challenge set](../tools/FaqBot.Evaluator/fixtures/challenge.jsonl). Both are visible synthetic sets. The comparison holds suggestion threshold 0.35, minimum margin 0.08 and K=4 fixed. It checks repository defaults, independent of any running server or environment overrides.

[Input checks](../tools/FaqBot.Evaluator/ReleaseSuite.cs) pin SHA-256 over UTF-8 text with LF line endings for both sets, seed, synonyms and reference. For a new benchmark, review labels separately and rerun the previous approved engine on the same questions before updating predictions and hashes together. Never generate the reference from the candidate. These results measure retrieval and routing only. They cannot estimate generated answer quality, customer resolution or savings.

## 繁體中文

**暫時保留 0.62。** 先分語言蒐集經授權、去識別化的真人問法，由獨立人員標註並保留一批不參與調整的題目。評估前先約定錯答和後備各自的代價。

- 中文運費題 (challenge-003) 找對運費說明 (shipping.fees)，信心值 0.319 低於建議門檻 0.35。即使把直答門檻降到 0.50 仍會走後備。
- 英文運費題 (challenge-011) 把訂單追蹤 (orders.track) 排在運費說明 (shipping.fees) 前，前兩名差距只有 0.009。應先查排序，這次後備避免了錯答。
- 註冊題 (dev-001) 的信心值為 0.573，前兩名差距 0.838。直答門檻降到 0.50 時，這一題從建議變成正確直答。

上方三條指令都會跑完整比較，僅採用指定門檻的兩組結果中較嚴重的一項決定結束碼，預設 0.62。可在輸出目錄開啟雙語互動報告 (index.html)、數據摘要 (summary.md) 與逐題原始結果 (results.json)。切換語言篩選只改變顯示數字，判定仍以完整題組為準。

- **暫緩 (HOLD)** 或**可能退步 (REGRESSION)** 回傳 1。新增錯答、範圍外直答、正確直答歸零或新出現全面後備，都要暫緩。若正確直答減少而錯答未減，則標示可能退步。
- **人工權衡 (REVIEW)** 回傳 3。正確直答與錯答同時減少、個別題目失去正解首位或原有服務、範圍外新增建議，都要逐題檢查。
- **未見退步 (NO_REGRESSION)** 或**無變化 (UNCHANGED)** 回傳 0。後者只表示每題首位與分流相同。分數仍可變動。
- 資料、輸出或反例驗證失敗時回傳 2，停止判定。兩個反例在基準副本測試，均須暫緩，還原後均須無變化。自訂單一題組加上 `--require-routing` 可檢出全面後備及範圍外直答。

固定基準 (baseline.jsonl) 取自舊版 `acbfe2a`。兩組合成題、知識庫、同義詞與基準均核對內容摘要。更新題庫時應先複核標註，再用前一個核准版本重跑相同題目，分開審查基準變更。實驗固定建議門檻 0.35、最低差距 0.08 和 K=4，使用專案設定，不讀取線上服務。只測檢索與分流，無法推論生成品質、客服解決率或成本節省。
