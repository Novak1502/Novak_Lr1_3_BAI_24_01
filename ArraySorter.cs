using System;
using System.Diagnostics;
using System.Threading;

namespace NovakLR_4_1_BAI_24_01
{
    public enum Kind
    {
        Bubble,
        Quick,
        Insertion,
        Shaker
    }

    public sealed class ArraySorter
    {
        private readonly object counterLock = new object();
        private long total;

        public long Total
        {
            get
            {
                lock (counterLock)
                {
                    return total;
                }
            }
        }

        public event Action<Kind, int>? Progress;
        public event Action<Kind, int[], long, double>? Completed;

        public void Sort(Kind kind, int[] array, CancellationToken token, bool slow)
        {
            long count = 0;
            int lastPercent = 0;
            var watch = Stopwatch.StartNew();

            void Report(int done, int steps)
            {
                token.ThrowIfCancellationRequested();

                int percent = (int)(100L * done / Math.Max(1, steps));
                if (percent <= lastPercent || percent >= 100)
                    return;

                lastPercent = percent;
                watch.Stop();

                Progress?.Invoke(kind, percent);

                // Демонстрационную паузу можно прервать кнопкой отмены.
                if (slow && token.WaitHandle.WaitOne(35))
                    token.ThrowIfCancellationRequested();

                watch.Start();
            }

            bool Greater(int left, int right)
            {
                // Проверяем отмену и внутри длинного прохода по массиву.
                if ((count & 255) == 0)
                    token.ThrowIfCancellationRequested();

                count++;
                return array[left] > array[right];
            }

            void Swap(int left, int right)
            {
                int value = array[left];
                array[left] = array[right];
                array[right] = value;
            }

            int n = array.Length;
            int placed = 0;

            void Quick(int left, int right)
            {
                while (left < right)
                {
                    int pivot = left;

                    for (int j = left; j < right; j++)
                    {
                        if (Greater(right, j))
                        {
                            Swap(pivot, j);
                            pivot++;
                        }
                    }

                    Swap(pivot, right);
                    Report(++placed, n);

                    // Меньшую часть сортируем рекурсивно.
                    if (pivot - left < right - pivot)
                    {
                        Quick(left, pivot - 1);
                        left = pivot + 1;
                    }
                    else
                    {
                        Quick(pivot + 1, right);
                        right = pivot - 1;
                    }
                }

                if (left == right)
                    Report(++placed, n);
            }

            token.ThrowIfCancellationRequested();

            switch (kind)
            {
                case Kind.Bubble:
                    for (int end = n - 1; end > 0; end--)
                    {
                        for (int j = 0; j < end; j++)
                        {
                            if (Greater(j, j + 1))
                                Swap(j, j + 1);
                        }

                        Report(n - end, n - 1);
                    }
                    break;

                case Kind.Quick:
                    Quick(0, n - 1);
                    break;

                case Kind.Insertion:
                    for (int i = 1; i < n; i++)
                    {
                        int key = array[i];
                        int j = i - 1;

                        // Пока ищем позицию вставки, key остаётся и в array[i].
                        while (j >= 0 && Greater(j, i))
                            j--;

                        if (j < 0)
                            count++; // Последняя проверка по методичке.

                        token.ThrowIfCancellationRequested();

                        if (j + 1 < i)
                            Array.Copy(array, j + 1, array, j + 2, i - j - 1);

                        array[j + 1] = key;
                        Report(i, n - 1);
                    }
                    break;

                case Kind.Shaker:
                    int left = 0;
                    int right = n - 1;

                    while (left < right)
                    {
                        bool moved = false;

                        for (int j = left; j < right; j++)
                        {
                            if (Greater(j, j + 1))
                            {
                                Swap(j, j + 1);
                                moved = true;
                            }
                        }

                        if (!moved)
                            break;

                        right--;
                        Report(left + n - 1 - right, n - 1);

                        moved = false;

                        for (int j = right; j > left; j--)
                        {
                            if (Greater(j - 1, j))
                            {
                                Swap(j - 1, j);
                                moved = true;
                            }
                        }

                        if (!moved)
                            break;

                        left++;
                        Report(left + n - 1 - right, n - 1);
                    }
                    break;
            }

            token.ThrowIfCancellationRequested();
            watch.Stop();

            lock (counterLock)
            {
                total += count;
            }

            Completed?.Invoke(kind, array, count, watch.Elapsed.TotalMilliseconds);
        }
    }
}