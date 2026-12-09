## 1\. Întrebarea

10. Ce prag de scor separă întrebările cu și fără răspuns?

## 2\. Rezultatele

Copiați aici cifrele afișate de program. 



| Configurația | Rezultate |
| - | - |
| C1 (prag = 0.70) | Precizie: 0.7812 (78.12%), Recall: 0.8333 (83.33%) — TP: 25, FP: 7, FN: 5, TN: 3, F1: 0.8064 |
| C2 (prag = 0.65) | Precizie: 0.7632 (76.32%), Recall: 0.9667 (96.67%) — TP: 29, FP: 9, FN: 1, TN: 1, F1: 0.8530 |
| C3 (prag = 0.75) | Precizie: 0.9286 (92.86%), Recall: 0.4333 (43.33%) — TP: 13, FP: 1, FN: 17, TN: 9, F1: 0.5909 |

## 3\. Concluzia și implementarea

* Configuratia aleasa: **C1 (prag = 0.70)** · de ce: ofera cel mai bun compromis intre acoperire si filtrarea intrebarilor fara raspuns (Precizie 78.12%, Recall 83.33%, F1 = 0.8064). La pragul mai mic C2 (0.65), desi F1 este 0.8530 datorita recall-ului ridicat (96.67%), sistemul aproape ca nu mai refuza intrebarile inexistente in regulament (9 False Positives din 10, TN = 1). La pragul mai mare C3 (0.75), filtrarea devine mult prea agresiva si respinge peste jumatate din intrebarile valide (FN = 17, Recall scade abrupt la 43.33%), iar false positive-urile ramase la 0.70 apar din suprapuneri lexicale pe termeni comuni de domeniu precum "biblioteca" (ex. *"Exista parcare pentru biciclete langa biblioteca?"* cu scor 0.729).
* Unde este implementata in aplicatie:
  * **Evaluare experimentala:** `Biblioteca.Agent/Program.cs` (optiunea `5` din meniu, cu salvarea metricilor detaliate in `results/`).
  * **Backend / API:** `Biblioteca/Api/LibraryApi.cs` — endpoint Minimal API `POST /api/ask` care interogheaza serviciul RAG (`RagSearchService`) si aplica pragul de incredere `0.70` (returnand sectiunea potrivita daca `score >= 0.70` sau mesaj de refuz explicit sub prag).
  * **Interfata Web (UI):** `Biblioteca/Controllers/HomeController.cs` (actiunea `Ask`), `Biblioteca/Views/Home/Ask.cshtml` (pagina dedicata cu testare interactiva si vizualizare scor vs. prag), `Biblioteca/Views/Home/Index.cshtml` si `Biblioteca/Views/Shared/_Layout.cshtml`.

## 4\. Folosirea AI

* Instrumente folosite: Claude
* La ce pași: Am folosit AI pentru aspectul paginii principale (`Views/Home/Index.cshtml`)