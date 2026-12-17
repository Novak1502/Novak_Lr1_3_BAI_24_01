using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Threading;

namespace NovakLR_4_1_BAI_24_01
{
    public partial class SortRow : ObservableObject
    {
        public Kind Kind { get; }
        public string Name { get; }
        public bool Busy { get; set; }

        [ObservableProperty]
        private int _percent;

        [ObservableProperty]
        private string _result = "";

        public SortRow(Kind kind, string name)
        {
            Kind = kind;
            Name = name;
        }
    }

    public partial class MainViewModel : ObservableObject
    {
        private readonly SynchronizationContext ui =
            SynchronizationContext.Current ?? new DispatcherSynchronizationContext();

        private readonly Queue<SortRow> queue = new Queue<SortRow>();
        private readonly SemaphoreSlim arrayGate = new SemaphoreSlim(1, 1);
        private readonly Stopwatch timer = new Stopwatch();

        private ArraySorter sorter = new ArraySorter();
        private CancellationTokenSource? cancellation;

        private int[]? original;
        private int[]? sharedArray;
        private SortRow? sharedOwner;

        private int running;
        private bool batch;

        public SortRow[] Rows { get; } =
        {
            new SortRow(Kind.Bubble, "Пузырьковая"),
            new SortRow(Kind.Quick, "Быстрая"),
            new SortRow(Kind.Insertion, "Вставками"),
            new SortRow(Kind.Shaker, "Шейкерная")
        };

        public int[] Limits { get; } = { 1, 2, 3, 4 };

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(GenerateCommand))]
        private string _size = "1000";

        [ObservableProperty]
        private int _limit = 4;

        [ObservableProperty]
        private bool _slow = true;

        [ObservableProperty]
        private bool _idle = true;

        [ObservableProperty]
        private string _preview = "";

        [ObservableProperty]
        private string _ownerStatus = "";

        [ObservableProperty]
        private string _summary = "Общее число сравнений: 0";

        private bool CanGenerate()
        {
            return Idle && int.TryParse(Size, out int size) && size > 0;
        }

        private bool CanRunBatch()
        {
            return Idle && original != null;
        }

        private bool CanRunOne(SortRow? row)
        {
            return original != null && !batch && row != null && !row.Busy
                && cancellation?.IsCancellationRequested != true;
        }

        private bool CanCancel()
        {
            return cancellation != null && !cancellation.IsCancellationRequested;
        }

        [RelayCommand(CanExecute = nameof(CanGenerate))]
        private void Generate()
        {
            var random = new Random();
            int[] values = new int[int.Parse(Size)];

            for (int i = 0; i < values.Length; i++)
                values[i] = random.Next(1000);

            original = values;
            Preview = "Исходный массив: " + Format(values, 20);

            ResetResults();
            Refresh();
        }

        private void ResetResults()
        {
            sorter = new ArraySorter();

            sorter.Progress += (kind, percent) =>
            {
                ui.Post(_ => Rows[(int)kind].Percent = percent, null);
            };

            sorter.Completed += (kind, array, count, milliseconds) =>
            {
                // В общем режиме читаем результат до освобождения семафора.
                // В UI передаём уже готовый текст.
                string numbers = Format(array, array.Length <= 10 ? 10 : 5);
                string text = $"{numbers} | {milliseconds:F2} мс | сравнений: {count}";

                ui.Post(_ =>
                {
                    Rows[(int)kind].Percent = 100;
                    Rows[(int)kind].Result = text;
                }, null);
            };

            OwnerStatus = "";
            Summary = "Общее число сравнений: 0";

            foreach (var row in Rows)
            {
                row.Percent = 0;
                row.Result = "";
            }
        }

        private static string Format(int[] array, int max)
        {
            return string.Join(", ", array.Take(max))
                + (array.Length > max ? "..." : "");
        }

        [RelayCommand(CanExecute = nameof(CanRunBatch))]
        private void RunCopies()
        {
            RunBatch(false);
        }

        [RelayCommand(CanExecute = nameof(CanRunBatch))]
        private void RunShared()
        {
            RunBatch(true);
        }

        private void RunBatch(bool shared)
        {
            ResetResults();
            batch = true;
            Begin(shared);

            foreach (var row in Rows)
                Enqueue(row);

            Pump();
        }

        [RelayCommand(CanExecute = nameof(CanRunOne))]
        private void RunOne(SortRow? row)
        {
            if (row == null)
                return;

            if (Idle)
                Begin(false);

            Enqueue(row);
            Pump();
        }

        private void Begin(bool shared)
        {
            // Один рабочий массив на всю серию в общем режиме.
            // Исходные числа хранятся отдельно в original.
            sharedArray = shared ? new int[original!.Length] : null;
            sharedOwner = null;

            cancellation = new CancellationTokenSource();
            Idle = false;

            OwnerStatus = shared
                ? "Ожидание доступа к общему массиву."
                : "Отдельные копии массива";

            timer.Restart();
        }

        private void Enqueue(SortRow row)
        {
            row.Busy = true;
            row.Percent = 0;
            row.Result = "В очереди";
            queue.Enqueue(row);
        }

        private void Pump()
        {
            // Создаём не больше выбранного количества рабочих потоков.
            while (queue.Count > 0 && running < Limit)
            {
                SortRow row = queue.Dequeue();

                int[] source = original!;
                int[]? common = sharedArray;
                bool slow = Slow;
                CancellationToken token = cancellation!.Token;

                running++;

                row.Result = common == null
                    ? "Сортируется..."
                    : "Ждёт доступа к массиву";

                var thread = new Thread(() => Work(row, source, common, slow, token))
                {
                    IsBackground = true
                };

                thread.Start();
            }

            Refresh();
        }

        private void Work(
            SortRow row,
            int[] source,
            int[]? common,
            bool slow,
            CancellationToken token)
        {
            string? status = null;

            try
            {
                if (common == null)
                {
                    // У каждого алгоритма своя копия исходных чисел.
                    int[] copy = (int[])source.Clone();
                    sorter.Sort(row.Kind, copy, token, slow);
                }
                else
                {
                    // Один поток получает доступ, остальные ждут.
                    arrayGate.Wait(token);

                    try
                    {
                        token.ThrowIfCancellationRequested();

                        sharedOwner ??= row;
                        string firstName = sharedOwner.Name;

                        ui.Post(_ =>
                        {
                            OwnerStatus = $"Первой получила доступ: {firstName}. " +
                                $"Сейчас сортирует: {row.Name}.";

                            row.Result = "Сортирует общий массив...";
                        }, null);

                        // Перед КАЖДОЙ сортировкой восстанавливаем
                        // исходные числа в том же общем массиве.
                        Array.Copy(source, common, source.Length);

                        // Семафор удерживается до завершения сортировки.
                        sorter.Sort(row.Kind, common, token, slow);
                    }
                    finally
                    {
                        arrayGate.Release();
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                status = "Прервано";
            }
            catch (Exception ex)
            {
                status = "Ошибка: " + ex.Message;
            }
            finally
            {
                ui.Post(_ => Finish(row, status), null);
            }
        }

        private void Finish(SortRow row, string? status)
        {
            if (status != null)
                row.Result = status;

            row.Busy = false;
            running--;

            if (running == 0 && queue.Count == 0)
            {
                timer.Stop();

                if (sharedOwner != null)
                    OwnerStatus = $"Первой получила доступ: {sharedOwner.Name}.";

                string state = cancellation!.IsCancellationRequested
                    ? "Прервано"
                    : "Завершено";

                Summary = $"{state}. Общее время: {timer.Elapsed.TotalMilliseconds:F1} мс. " +
                    $"Общее число сравнений: {sorter.Total}";

                cancellation.Dispose();
                cancellation = null;
                batch = false;
                Idle = true;
            }
            else
            {
                Summary = $"Общее число сравнений: {sorter.Total}";
            }

            Pump();
        }

        [RelayCommand(CanExecute = nameof(CanCancel))]
        private void Cancel()
        {
            cancellation!.Cancel();

            while (queue.Count > 0)
            {
                SortRow row = queue.Dequeue();
                row.Result = "Прервано в очереди";
                row.Busy = false;
            }

            Refresh();
        }

        public void StopOnClose()
        {
            if (CanCancel())
                Cancel();
        }

        private void Refresh()
        {
            GenerateCommand.NotifyCanExecuteChanged();
            RunOneCommand.NotifyCanExecuteChanged();
            RunCopiesCommand.NotifyCanExecuteChanged();
            RunSharedCommand.NotifyCanExecuteChanged();
            CancelCommand.NotifyCanExecuteChanged();
        }
    }
}