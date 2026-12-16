using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Domain.Entities.Finance.Calculations;

namespace LogicPOS.App.Views;

/// <summary>Picks the correct VAT rate of each invoiced line, for a credit or debit note that changes only the VAT.</summary>
public partial class VatCorrectionPanel : UserControl
{
    private List<Row> _rows = [];

    public VatCorrectionPanel()
    {
        InitializeComponent();
    }

    /// <summary>Raised when the operator picks another rate.</summary>
    public event Action? Changed;

    public IReadOnlyList<VatCorrectionLine> Lines => _rows.Select(row => row.Line).ToList();

    public string? ExemptionText => ReasonRow.IsVisible ? (ReasonBox.SelectedItem as PosLookupItem)?.Label : null;

    public void Load(
        IEnumerable<VatCorrectionLine> lines,
        IReadOnlyList<PosVatOption> rates,
        IReadOnlyList<PosLookupItem> exemptions)
    {
        _rows = lines.Select(line => new Row(line, rates, OnRatePicked)).ToList();
        Grid.ItemsSource = _rows;
        ReasonBox.ItemsSource = exemptions.Where(item => item.Id != Guid.Empty).ToList();
        ReasonRow.IsVisible = false;
    }

    private void OnRatePicked()
    {
        ReasonRow.IsVisible = _rows.Any(row => row.Line.NeedsExemptionReason);
        Changed?.Invoke();
    }

    private sealed class Row : INotifyPropertyChanged
    {
        private readonly Action _picked;
        private PosVatOption? _selectedRate;

        public Row(VatCorrectionLine line, IReadOnlyList<PosVatOption> rates, Action picked)
        {
            Line = line;
            _picked = picked;
            Rates = rates.Any(rate => rate.Id == line.ChargedRateId)
                ? rates
                : [new PosVatOption(line.ChargedRateId, Percent(line.ChargedRate), line.ChargedRate), .. rates];
            _selectedRate = Rates.First(rate => rate.Id == line.CorrectRateId);
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public VatCorrectionLine Line { get; }
        public IReadOnlyList<PosVatOption> Rates { get; }
        public string Code => Line.Code;
        public string Designation => Line.Designation;
        public string BaseText => Amount(Line.TaxableBase);
        public string ChargedRateText => Percent(Line.ChargedRate);
        public string ChargedVatText => Amount(Line.ChargedVat);
        public string CorrectionText => Amount(Math.Abs(Line.Correction));
        public string RateName => "Taxa correta: " + Line.Designation;

        public PosVatOption? SelectedRate
        {
            get => _selectedRate;
            set
            {
                // The grid clears the selection while it recycles rows.
                if (value is null || value.Id == _selectedRate?.Id)
                {
                    return;
                }

                _selectedRate = value;
                Line.Correct(value.Id, value.Percentage);
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedRate)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CorrectionText)));
                _picked();
            }
        }

        private static string Amount(decimal value) => value.ToString("N2", CultureInfo.CurrentCulture);

        private static string Percent(decimal value) => value.ToString("0.##", CultureInfo.CurrentCulture) + "%";
    }
}
