using System;
using System.Linq;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;
using System.Drawing;

namespace SPSLASTAMIN
{
    public partial class Form1 : Form
    {
        // Konstanta untuk MP34DT06J
        private const double ADC_FS = 32768.0;
        private const double S_o = -26.0;
        private double K_calibration;

        // Timer untuk simulasi data real-time
        private Random random = new Random();
        private int timeStep = 0;
        private int freqUpdateCounter = 0; // Counter untuk update freq domain

        // ⭐ COUNTER untuk setiap sensor (berbeda sampling rate)
        private int counterMPU = 0;      // MPU6050: Fast (seismic perlu sampling tinggi)
        private int counterES4 = 0;      // ES4-SO2: Slow (gas berubah lambat)
        private int counterTILT = 0;     // TILT-57A: Medium (tilt berubah sedang)
        private int counterMLX = 0;      // MLX90614: Fast (suhu IR cepat)
        private int counterMP34 = 0;     // MP34DT06J: Very Fast (audio/infrasound)

        // ⭐ SAMPLING INTERVAL untuk setiap sensor (Nyquist: fs = 2×fmax)
        // Timer base = 100ms (10 Hz) → 1 tick = 100ms
        private const int INTERVAL_MPU = 5;    // fmax=10Hz → fs=20Hz → 50ms → setiap 0.5 tick ≈ 5 ticks per 10 samples
        private const int INTERVAL_ES4 = 5000; // fmax=0.01Hz → fs=0.02Hz → 50s → setiap 500 ticks
        private const int INTERVAL_TILT = 3;   // fmax=20Hz → fs=40Hz → 25ms → setiap 0.25 tick ≈ 3 ticks per 10 samples
        private const int INTERVAL_MLX = 2;    // fmax=28Hz → fs=56Hz → 18ms → setiap 0.18 tick ≈ 2 ticks per 10 samples
        private const int INTERVAL_MP34 = 3;   // fmax=20Hz → fs=40Hz → 25ms → setiap 0.25 tick ≈ 3 ticks per 10 samples

        // ⭐ BUFFER untuk menyimpan history data (ROLLING WINDOW)
        private const int WINDOW_SIZE = 100;
        private const int FREQ_UPDATE_INTERVAL = 10; // Update freq setiap 1 detik
        private System.Collections.Generic.Queue<double> bufferMPU = new System.Collections.Generic.Queue<double>();
        private System.Collections.Generic.Queue<double> bufferES4 = new System.Collections.Generic.Queue<double>();
        private System.Collections.Generic.Queue<double> bufferTILT = new System.Collections.Generic.Queue<double>();
        private System.Collections.Generic.Queue<double> bufferMLX = new System.Collections.Generic.Queue<double>();
        private System.Collections.Generic.Queue<double> bufferMP34 = new System.Collections.Generic.Queue<double>();

        public Form1()
        {
            InitializeComponent();

            // ⭐ Setup scrollable layout SEBELUM initialize charts
            SetupScrollableLayout();

            InitializeCharts();
            CalculateKCalibration();

            // ⭐ Setup gambar di panel kanan
            SetupImagePanel();

            // Setup timer untuk update data
            timerUpdate.Interval = 100; // ⭐ Update setiap 100ms untuk grafik smooth
            timerUpdate.Tick += TimerUpdate_Tick;

            // Setup button initial state
            btnStop.Enabled = false;

            // Maximize window
            this.WindowState = FormWindowState.Maximized;
        }

        // ⭐ SETUP IMAGE PANEL - Tambah gambar HD di panel kanan
        private void SetupImagePanel()
        {
            // Buat PictureBox untuk gambar
            PictureBox pictureBox = new PictureBox();
            pictureBox.Name = "mainPictureBox";
            pictureBox.Location = new Point(10, 10);
            pictureBox.Size = new Size(380, 250);
            pictureBox.SizeMode = PictureBoxSizeMode.Zoom; // Zoom dengan aspect ratio
            pictureBox.BackColor = System.Drawing.Color.White;
            pictureBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            // ⭐⭐⭐ SETTING HD - ANTI BLUR ⭐⭐⭐
            // 1. High quality rendering
            pictureBox.Paint += (s, e) =>
            {
                e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                e.Graphics.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;
            };

            // Load gambar
            try
            {
                string imagePath = @"C:\Users\ASUS\Downloads\3dspsamin.png"; 

                if (System.IO.File.Exists(imagePath))
                {
                    // ⭐ Load gambar dengan kualitas tinggi
                    using (var stream = new System.IO.FileStream(imagePath, System.IO.FileMode.Open, System.IO.FileAccess.Read))
                    {
                        pictureBox.Image = Image.FromStream(stream);
                    }
                }
                else
                {
                    pictureBox.Paint += PictureBox_PlaceholderPaint;
                }
            }
            catch
            {
                pictureBox.Paint += PictureBox_PlaceholderPaint;
            }

            // Tambahkan ke panel3
            panel3.Controls.Add(pictureBox);
            pictureBox.BringToFront();
        }

        // Event untuk gambar placeholder jika file tidak ditemukan
        private void PictureBox_PlaceholderPaint(object sender, PaintEventArgs e)
        {
            PictureBox pb = sender as PictureBox;
            if (pb != null)
            {
                // Gambar placeholder text
                string text = "Place your image here\n\nEdit path in SetupImagePanel()\n\nLine 80:\nstring imagePath = @\"C:\\path\\to\\your\\image.png\";";
                Font font = new Font("Arial", 12, FontStyle.Regular);
                StringFormat format = new StringFormat();
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;

                RectangleF rect = new RectangleF(10, 10, pb.Width - 20, pb.Height - 20);
                e.Graphics.DrawString(text, font, Brushes.Gray, rect, format);

                // Gambar border
                e.Graphics.DrawRectangle(new Pen(Color.LightGray, 2),
                    10, 10, pb.Width - 20, pb.Height - 20);
            }
        }

        // ⭐ SETUP SCROLLABLE LAYOUT - VERTIKAL ONLY
        private void SetupScrollableLayout()
        {
            // Setup docking untuk panel kiri dan kanan
            panel1.Dock = DockStyle.Left;
            panel1.Width = 330;
            panel1.AutoScroll = true; // ⭐ Enable scroll untuk sidebar
            panel1.AutoScrollMinSize = new System.Drawing.Size(0, 800); // ⭐ Set minimum height

            panel3.Dock = DockStyle.Right;
            panel3.Width = 400;

            // Buat panel scrollable HANYA VERTIKAL
            Panel scrollablePanel = new Panel();
            scrollablePanel.Name = "scrollableChartPanel";
            scrollablePanel.Dock = DockStyle.Fill;
            scrollablePanel.BackColor = System.Drawing.Color.White;
            scrollablePanel.AutoScroll = true;

            // ⭐ KUNCI HORIZONTAL SCROLL
            scrollablePanel.HorizontalScroll.Enabled = false;
            scrollablePanel.HorizontalScroll.Visible = false;
            scrollablePanel.HorizontalScroll.Maximum = 0;

            // Pindahkan tableLayoutPanel1 ke scrollablePanel
            if (this.Controls.Contains(tableLayoutPanel1))
            {
                this.Controls.Remove(tableLayoutPanel1);
            }

            // Setup tableLayoutPanel1
            tableLayoutPanel1.Dock = DockStyle.Top;
            tableLayoutPanel1.AutoSize = true;
            tableLayoutPanel1.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            // Tambahkan ke scrollablePanel
            scrollablePanel.Controls.Add(tableLayoutPanel1);

            // Tambahkan scrollablePanel ke form
            this.Controls.Add(scrollablePanel);
            scrollablePanel.BringToFront();

            // Sembunyikan panel2
            if (panel2 != null)
            {
                panel2.Visible = false;
            }

            // Event untuk adjust width saat resize
            this.Load += (s, e) => AdjustChartWidth(scrollablePanel);
            this.Resize += (s, e) => AdjustChartWidth(scrollablePanel);
        }

        // ⭐ METHOD - Adjust chart width agar pas dengan container
        private void AdjustChartWidth(Panel container)
        {
            if (tableLayoutPanel1 == null || container == null) return;

            // Width untuk tableLayoutPanel
            int availableWidth = container.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 10;
            tableLayoutPanel1.Width = availableWidth;

            // Width untuk setiap chart (2 kolom)
            int chartWidth = (availableWidth - 30) / 2;

            // Update ukuran semua chart
            foreach (Control ctrl in tableLayoutPanel1.Controls)
            {
                if (ctrl is Chart chart)
                {
                    chart.Width = chartWidth;
                }
            }
        }

        // Hitung K_calibration untuk MP34DT06J (hanya sekali)
        private void CalculateKCalibration()
        {
            K_calibration = 1.0 / (ADC_FS * Math.Pow(10, S_o / 20.0));
            // K ≈ 0.0006325 Pa/unit ADC
        }

        // Initialize all charts
        private void InitializeCharts()
        {
            // Setup TIME DOMAIN charts (kolom kiri)
            SetupTimeChart(time_MPU6050, "MPU6050 - Seismic (Time)", "Time (s)", "Acceleration (m/s²)");
            SetupTimeChart(time_ES4SO250, "ES4-SO2-50 - Gas SO2 (Time)", "Time (s)", "Concentration (ppm)");
            SetupTimeChart(time_TILT57A, "TILT-57A - Tiltmeter (Time)", "Time (s)", "Tilt (°)");
            SetupTimeChart(time_MLX90614, "MLX90614 - IR Temperature (Time)", "Time (s)", "ΔT (°C)");
            SetupTimeChart(time_MP34DT06J, "MP34DT06J - Acoustic (Time)", "Time (s)", "Pressure (Pa)");

            // Setup FREQUENCY DOMAIN charts (kolom kanan)
            SetupFreqChart(freq_MPU6050, "MPU6050 - Seismic (Freq)", "Frequency (Hz)", "Magnitude", 0, 10);
            SetupFreqChart(freq_ES4SO250, "ES4-SO2-50 - Gas SO2 (Freq)", "Frequency (Hz)", "Magnitude", 0, 0.01);
            SetupFreqChart(freq_TILT57A, "TILT-57A - Tiltmeter (Freq)", "Frequency (Hz)", "Magnitude", 0, 20);
            SetupFreqChart(freq_MLX90614, "MLX90614 - IR (Freq)", "Frequency (Hz)", "Magnitude", 11, 28); // ⭐ DIUBAH: 11-28 Hz
            SetupFreqChart(freq_MP34DT06J, "MP34DT06J - Acoustic (Freq)", "Frequency (Hz)", "Magnitude", 0, 20);

            // Setup S-Domain dan Z-Domain
            SetupDomainChart(sDomain, "S-Domain Analysis", "Real", "Imaginary");
            SetupDomainChart(zDomain, "Z-Domain Analysis", "Real", "Imaginary");
        }

        private void SetupTimeChart(Chart chart, string title, string xLabel, string yLabel)
        {
            chart.Series.Clear();
            chart.Series.Add("Series1");
            chart.Series["Series1"].ChartType = SeriesChartType.Line;
            chart.Series["Series1"].Color = System.Drawing.Color.DodgerBlue;
            chart.Series["Series1"].BorderWidth = 2;

            // ⭐⭐⭐ HAPUS LEGEND ⭐⭐⭐
            chart.Legends.Clear();

            chart.ChartAreas[0].AxisX.Title = xLabel;
            chart.ChartAreas[0].AxisY.Title = yLabel;
            chart.Titles.Clear();
            chart.Titles.Add(title);

            // ⭐ FIXED AXIS - Mulai dari 0
            chart.ChartAreas[0].AxisX.Minimum = 0;
            chart.ChartAreas[0].AxisX.Maximum = 10; // 10 detik window

            chart.ChartAreas[0].AxisX.MajorGrid.Enabled = true;
            chart.ChartAreas[0].AxisY.MajorGrid.Enabled = true;
            chart.ChartAreas[0].AxisX.MajorGrid.LineColor = System.Drawing.Color.LightGray;
            chart.ChartAreas[0].AxisY.MajorGrid.LineColor = System.Drawing.Color.LightGray;
        }

        private void SetupFreqChart(Chart chart, string title, string xLabel, string yLabel, double minFreq, double maxFreq)
        {
            chart.Series.Clear();
            chart.Series.Add("Series1");
            chart.Series["Series1"].ChartType = SeriesChartType.Column;
            chart.Series["Series1"].Color = System.Drawing.Color.OrangeRed;

            // ⭐⭐⭐ HAPUS LEGEND ⭐⭐⭐
            chart.Legends.Clear();

            chart.ChartAreas[0].AxisX.Title = xLabel;
            chart.ChartAreas[0].AxisY.Title = yLabel;
            chart.ChartAreas[0].AxisX.Minimum = minFreq;
            chart.ChartAreas[0].AxisX.Maximum = maxFreq;

            chart.Titles.Clear();
            chart.Titles.Add(title);

            chart.ChartAreas[0].AxisX.MajorGrid.Enabled = true;
            chart.ChartAreas[0].AxisY.MajorGrid.Enabled = true;
            chart.ChartAreas[0].AxisX.MajorGrid.LineColor = System.Drawing.Color.LightGray;
            chart.ChartAreas[0].AxisY.MajorGrid.LineColor = System.Drawing.Color.LightGray;
        }

        private void SetupDomainChart(Chart chart, string title, string xLabel, string yLabel)
        {
            chart.Series.Clear();
            chart.Series.Add("Series1");
            chart.Series["Series1"].ChartType = SeriesChartType.Point;
            chart.Series["Series1"].Color = System.Drawing.Color.Green;
            chart.Series["Series1"].MarkerSize = 8;
            chart.Series["Series1"].MarkerStyle = MarkerStyle.Circle;

            // ⭐⭐⭐ HAPUS LEGEND ⭐⭐⭐
            chart.Legends.Clear();

            chart.ChartAreas[0].AxisX.Title = xLabel;
            chart.ChartAreas[0].AxisY.Title = yLabel;
            chart.Titles.Clear();
            chart.Titles.Add(title);

            chart.ChartAreas[0].AxisX.Crossing = 0;
            chart.ChartAreas[0].AxisY.Crossing = 0;
            chart.ChartAreas[0].AxisX.MajorGrid.Enabled = true;
            chart.ChartAreas[0].AxisY.MajorGrid.Enabled = true;
        }

        // Event handlers kosong untuk fix error
        private void groupBox1_Enter(object sender, EventArgs e) { }
        private void panel3_Paint(object sender, PaintEventArgs e) { }

        // Event handlers untuk NumericUpDown - langsung update saat nilai berubah
        private void numSampleRate_ValueChanged(object sender, EventArgs e)
        {
            if (timerUpdate.Enabled) UpdatePredictions();
        }

        private void numSensitivity_ValueChanged(object sender, EventArgs e)
        {
            if (timerUpdate.Enabled) UpdatePredictions();
        }

        private void numTilt_ValueChanged(object sender, EventArgs e)
        {
            if (timerUpdate.Enabled) UpdatePredictions();
        }

        private void numLZero_ValueChanged(object sender, EventArgs e)
        {
            if (timerUpdate.Enabled) UpdatePredictions();
        }

        private void numSensitivityS_ValueChanged(object sender, EventArgs e)
        {
            if (timerUpdate.Enabled) UpdatePredictions();
        }

        private void numAlpha_ValueChanged(object sender, EventArgs e)
        {
            if (timerUpdate.Enabled) UpdatePredictions();
        }

        private void numTBase_ValueChanged(object sender, EventArgs e)
        {
            if (timerUpdate.Enabled) UpdatePredictions();
        }

        private void numKCalibration_ValueChanged(object sender, EventArgs e)
        {
            if (timerUpdate.Enabled) UpdatePredictions();
        }

        // Timer tick event
        private void TimerUpdate_Tick(object sender, EventArgs e)
        {
            timeStep++;
            UpdatePredictions();
        }

        // Event handlers untuk buttons
        private void btnStart_Click(object sender, EventArgs e)
        {
            timerUpdate.Start();
            btnStart.Enabled = false;
            btnStop.Enabled = true;
            btnRestart.Enabled = true;
        }

        private void btnStop_Click(object sender, EventArgs e)
        {
            timerUpdate.Stop();
            btnStart.Enabled = true;
            btnStop.Enabled = false;
        }

        private void btnRestart_Click(object sender, EventArgs e)
        {
            timerUpdate.Stop();
            timeStep = 0;
            freqUpdateCounter = 0;

            // ⭐ Reset semua counter sensor
            counterMPU = 0;
            counterES4 = 0;
            counterTILT = 0;
            counterMLX = 0;
            counterMP34 = 0;

            // ⭐ CLEAR BUFFERS
            bufferMPU.Clear();
            bufferES4.Clear();
            bufferTILT.Clear();
            bufferMLX.Clear();
            bufferMP34.Clear();

            // Clear all charts
            foreach (var chart in new[] {
                time_MPU6050, time_ES4SO250, time_TILT57A, time_MLX90614, time_MP34DT06J,
                freq_MPU6050, freq_ES4SO250, freq_TILT57A, freq_MLX90614, freq_MP34DT06J,
                sDomain, zDomain
            })
            {
                if (chart.Series.Count > 0)
                    chart.Series["Series1"].Points.Clear();
            }

            timerUpdate.Start();
            btnStart.Enabled = false;
            btnStop.Enabled = true;
        }

        // Main prediction update function
        private void UpdatePredictions()
        {
            // Ambil nilai dari NumericUpDown controls
            double sampleRate = (double)numericSampleRate.Value;
            double sensitivity = (double)numericSensitivity.Value;
            double alphaTilt = (double)numericαTilt.Value;
            double iZero = (double)numericIzero.Value;
            double sensitivityS = (double)numericSensitivityS.Value;
            double alpha = (double)numericα.Value;
            double tBase = (double)numericTbase.Value;
            double kCalib = (double)numericKcalibration.Value;

            // Jika semua nilai 0, gunakan nilai default
            if (sampleRate == 0) sampleRate = 1;
            if (sensitivity == 0) sensitivity = 1;
            if (alphaTilt == 0) alphaTilt = 1;
            if (sensitivityS == 0) sensitivityS = 1;
            if (alpha == 0) alpha = 1;
            if (kCalib == 0) kCalib = 1;

            // ⭐ GENERATE SATU SAMPLE BARU (bukan 100 sekaligus!)
            double t = timeStep * 0.1; // Time in seconds

            // MPU6050: A_total(t) = sqrt(Ax² + Ay² + Az²)
            double ax = sampleRate * Math.Sin(2 * Math.PI * 5 * t) + (random.NextDouble() - 0.5) * 0.3;
            double ay = sensitivity * Math.Cos(2 * Math.PI * 3 * t) + (random.NextDouble() - 0.5) * 0.3;
            double az = alphaTilt * Math.Sin(2 * Math.PI * 7 * t) + (random.NextDouble() - 0.5) * 0.3;
            double valueMPU = Math.Sqrt(ax * ax + ay * ay + az * az);

            // ES4-SO2-50: C_SO2(t) = (I_terukur - I_nol) / S
            double iTerukur = 50 + 20 * Math.Sin(2 * Math.PI * 0.005 * t) + (random.NextDouble() - 0.5) * 2;
            double valueES4 = (iTerukur - iZero) / sensitivityS;

            // TILT-57A: P(t) = α * X(t)
            double x_t = Math.Sin(2 * Math.PI * 10 * t) + (random.NextDouble() - 0.5) * 0.1;
            double valueTILT = alpha * x_t;

            // MLX90614: ΔT(t) = [(Data_Raw * 0.02) - 273.15] - T_dasar
            double dataRaw = 14000 + 1000 * Math.Sin(2 * Math.PI * 50 * t) + (random.NextDouble() - 0.5) * 50;
            double valueMLX = ((dataRaw * 0.02) - 273.15) - tBase;

            // MP34DT06J: P(t) = ADC_sample(t) * K
            double adcSample = 1000 * Math.Sin(2 * Math.PI * 10 * t) + (random.NextDouble() - 0.5) * 200;
            double valueMP34 = adcSample * K_calibration * kCalib;

            // ⭐ TAMBAHKAN ke BUFFER (Rolling Window)
            AddToBuffer(bufferMPU, valueMPU);
            AddToBuffer(bufferES4, valueES4);
            AddToBuffer(bufferTILT, valueTILT);
            AddToBuffer(bufferMLX, valueMLX);
            AddToBuffer(bufferMP34, valueMP34);

            // ⭐ UPDATE TIME DOMAIN CHARTS dengan buffer
            UpdateTimeChartFromBuffer(time_MPU6050, bufferMPU);
            UpdateTimeChartFromBuffer(time_ES4SO250, bufferES4);
            UpdateTimeChartFromBuffer(time_TILT57A, bufferTILT);
            UpdateTimeChartFromBuffer(time_MLX90614, bufferMLX);
            UpdateTimeChartFromBuffer(time_MP34DT06J, bufferMP34);

            // ⭐ UPDATE FREQ DOMAIN hanya setiap N kali (lebih lambat)
            freqUpdateCounter++;
            if (freqUpdateCounter >= FREQ_UPDATE_INTERVAL)
            {
                freqUpdateCounter = 0;

                // Calculate and update frequency domain charts
                UpdateFreqChart(freq_MPU6050, bufferMPU.ToArray(), 0, 10);
                UpdateFreqChart(freq_ES4SO250, bufferES4.ToArray(), 0, 0.01);
                UpdateFreqChart(freq_TILT57A, bufferTILT.ToArray(), 0, 20);
                UpdateFreqChart(freq_MLX90614, bufferMLX.ToArray(), 11, 28); // ⭐ DIUBAH: 11-28 Hz
                UpdateFreqChart(freq_MP34DT06J, bufferMP34.ToArray(), 0, 20);

                // Update S-Domain and Z-Domain
                UpdateSDomain(bufferMPU.ToArray());
                UpdateZDomain(bufferMPU.ToArray());
            }
            ;
        }

        // ⭐ HELPER - Tambahkan data ke buffer dengan rolling window
        private void AddToBuffer(System.Collections.Generic.Queue<double> buffer, double value)
        {
            buffer.Enqueue(value);
            if (buffer.Count > WINDOW_SIZE)
            {
                buffer.Dequeue(); // Hapus data terlama
            }
        }

        // ⭐ UPDATE TIME CHART dari BUFFER (smooth & continuous)
        private void UpdateTimeChartFromBuffer(Chart chart, System.Collections.Generic.Queue<double> buffer)
        {
            chart.Series["Series1"].Points.Clear();

            // ⭐ SELALU mulai dari index 0 (nempel sumbu Y)
            int index = 0;
            foreach (double value in buffer)
            {
                chart.Series["Series1"].Points.AddXY(index * 0.1, value);
                index++;
            }

            // ⭐ Pastikan axis X selalu dari 0
            chart.ChartAreas[0].AxisX.Minimum = 0;
            chart.ChartAreas[0].AxisX.Maximum = 10;
        }

        private void UpdateFreqChart(Chart chart, double[] timeData, double minFreq, double maxFreq)
        {
            if (timeData.Length == 0) return;

            // Simple FFT approximation (untuk demo)
            int bins = 50;
            double[] freqMagnitude = new double[bins];

            for (int i = 0; i < bins; i++)
            {
                double freq = minFreq + (maxFreq - minFreq) * i / bins;
                double magnitude = 0;

                for (int j = 0; j < timeData.Length; j++)
                {
                    magnitude += timeData[j] * Math.Cos(2 * Math.PI * freq * j * 0.1);
                }

                freqMagnitude[i] = Math.Abs(magnitude) / timeData.Length;
            }

            chart.Series["Series1"].Points.Clear();
            for (int i = 0; i < bins; i++)
            {
                double freq = minFreq + (maxFreq - minFreq) * i / bins;
                chart.Series["Series1"].Points.AddXY(freq, freqMagnitude[i]);
            }
        }

        private void UpdateSDomain(double[] data)
        {
            if (data.Length == 0) return;

            sDomain.Series["Series1"].Points.Clear();

            // ⭐⭐⭐ S-DOMAIN: POLES & ZEROS (TEORI LAPLACE) ⭐⭐⭐

            // 1. POLES (×) - Harus di LEFT-HALF PLANE (real < 0) untuk STABLE
            // Contoh: second-order system dengan damping
            double zeta = 0.3 + (random.NextDouble() - 0.5) * 0.1; // damping ratio (0.2-0.4)
            double wn = 5.0 + (random.NextDouble() - 0.5) * 1.0;   // natural freq (4-6 rad/s)

            // Poles: s = -ζωn ± jωn√(1-ζ²)
            double real_pole = -zeta * wn;
            double imag_pole = wn * Math.Sqrt(1 - zeta * zeta);

            // Pole pair (conjugate)
            sDomain.Series["Series1"].Points.AddXY(real_pole, imag_pole);
            sDomain.Series["Series1"].Points.AddXY(real_pole, -imag_pole);
            sDomain.Series["Series1"].Points[sDomain.Series["Series1"].Points.Count - 1].MarkerStyle = MarkerStyle.Cross;
            sDomain.Series["Series1"].Points[sDomain.Series["Series1"].Points.Count - 2].MarkerStyle = MarkerStyle.Cross;
            sDomain.Series["Series1"].Points[sDomain.Series["Series1"].Points.Count - 1].Color = System.Drawing.Color.Red;
            sDomain.Series["Series1"].Points[sDomain.Series["Series1"].Points.Count - 2].Color = System.Drawing.Color.Red;

            // Additional real pole (faster decay)
            double real_pole2 = -10.0 - random.NextDouble() * 5.0;
            sDomain.Series["Series1"].Points.AddXY(real_pole2, 0);
            sDomain.Series["Series1"].Points[sDomain.Series["Series1"].Points.Count - 1].MarkerStyle = MarkerStyle.Cross;
            sDomain.Series["Series1"].Points[sDomain.Series["Series1"].Points.Count - 1].Color = System.Drawing.Color.Red;

            // 2. ZEROS (○) - Bisa di mana saja (biasanya lebih dekat ke origin)
            double real_zero1 = -2.0 + (random.NextDouble() - 0.5) * 1.0;
            double imag_zero1 = 3.0 + (random.NextDouble() - 0.5) * 1.0;
            sDomain.Series["Series1"].Points.AddXY(real_zero1, imag_zero1);
            sDomain.Series["Series1"].Points.AddXY(real_zero1, -imag_zero1);
            sDomain.Series["Series1"].Points[sDomain.Series["Series1"].Points.Count - 1].MarkerStyle = MarkerStyle.Circle;
            sDomain.Series["Series1"].Points[sDomain.Series["Series1"].Points.Count - 2].MarkerStyle = MarkerStyle.Circle;
            sDomain.Series["Series1"].Points[sDomain.Series["Series1"].Points.Count - 1].Color = System.Drawing.Color.Blue;
            sDomain.Series["Series1"].Points[sDomain.Series["Series1"].Points.Count - 2].Color = System.Drawing.Color.Blue;

            // 3. GAMBAR IMAGINARY AXIS (batas stabilitas)
            for (double y = -15; y <= 15; y += 0.5)
            {
                sDomain.Series["Series1"].Points.AddXY(0, y);
                sDomain.Series["Series1"].Points[sDomain.Series["Series1"].Points.Count - 1].MarkerSize = 2;
                sDomain.Series["Series1"].Points[sDomain.Series["Series1"].Points.Count - 1].Color = System.Drawing.Color.Gray;
            }

            // Set axis limits
            sDomain.ChartAreas[0].AxisX.Minimum = -15;
            sDomain.ChartAreas[0].AxisX.Maximum = 5;
            sDomain.ChartAreas[0].AxisY.Minimum = -15;
            sDomain.ChartAreas[0].AxisY.Maximum = 15;
        }

        private void UpdateZDomain(double[] data)
        {
            if (data.Length == 0) return;

            zDomain.Series["Series1"].Points.Clear();

            // ⭐⭐⭐ Z-DOMAIN: POLES & ZEROS (TEORI DISCRETE) ⭐⭐⭐

            // 1. GAMBAR UNIT CIRCLE (batas stabilitas: |z| = 1)
            for (int i = 0; i <= 100; i++)
            {
                double angle = 2 * Math.PI * i / 100;
                double x = Math.Cos(angle);
                double y = Math.Sin(angle);
                zDomain.Series["Series1"].Points.AddXY(x, y);
                zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 1].MarkerSize = 3;
                zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 1].Color = System.Drawing.Color.Gray;
            }

            // 2. POLES (×) - HARUS DI DALAM UNIT CIRCLE (|z| < 1) untuk STABLE
            // Contoh: discrete resonator dengan damping
            double r_pole = 0.7 + (random.NextDouble() - 0.5) * 0.1; // radius (0.65-0.75)
            double theta_pole = Math.PI / 4 + (random.NextDouble() - 0.5) * 0.2; // angle

            // Pole pair (conjugate)
            double real_pole = r_pole * Math.Cos(theta_pole);
            double imag_pole = r_pole * Math.Sin(theta_pole);
            zDomain.Series["Series1"].Points.AddXY(real_pole, imag_pole);
            zDomain.Series["Series1"].Points.AddXY(real_pole, -imag_pole);
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 1].MarkerStyle = MarkerStyle.Cross;
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 2].MarkerStyle = MarkerStyle.Cross;
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 1].MarkerSize = 12;
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 2].MarkerSize = 12;
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 1].Color = System.Drawing.Color.Red;
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 2].Color = System.Drawing.Color.Red;

            // Real pole (on real axis, inside unit circle)
            double real_pole2 = 0.5 + (random.NextDouble() - 0.5) * 0.2;
            zDomain.Series["Series1"].Points.AddXY(real_pole2, 0);
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 1].MarkerStyle = MarkerStyle.Cross;
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 1].MarkerSize = 12;
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 1].Color = System.Drawing.Color.Red;

            // 3. ZEROS (○) - Bisa di luar/dalam unit circle
            double r_zero = 1.2; // di luar unit circle
            double theta_zero = Math.PI / 3;
            double real_zero = r_zero * Math.Cos(theta_zero);
            double imag_zero = r_zero * Math.Sin(theta_zero);
            zDomain.Series["Series1"].Points.AddXY(real_zero, imag_zero);
            zDomain.Series["Series1"].Points.AddXY(real_zero, -imag_zero);
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 1].MarkerStyle = MarkerStyle.Circle;
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 2].MarkerStyle = MarkerStyle.Circle;
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 1].MarkerSize = 12;
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 2].MarkerSize = 12;
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 1].Color = System.Drawing.Color.Blue;
            zDomain.Series["Series1"].Points[zDomain.Series["Series1"].Points.Count - 2].Color = System.Drawing.Color.Blue;

            // Set axis limits
            zDomain.ChartAreas[0].AxisX.Minimum = -1.5;
            zDomain.ChartAreas[0].AxisX.Maximum = 1.5;
            zDomain.ChartAreas[0].AxisY.Minimum = -1.5;
            zDomain.ChartAreas[0].AxisY.Maximum = 1.5;
        }
    }
}