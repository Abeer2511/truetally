import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useImportBatches } from '../hooks/useImportBatches';
import { Card } from '../components/ui/Card';
import { Button } from '../components/ui/Button';
import { TypeDot } from '../components/ui/TypeDot';
import { TransactionType, ImportBatch } from '../types/models';
import { useCurrency } from '../hooks/useCurrency';
import { SAMPLE_CSV_CONTENT } from '../data/initialData';
import {
  UploadCloud,
  FileSpreadsheet,
  CheckCircle2,
  ArrowRight,
} from 'lucide-react';

type ParsedRow = {
  date: string;
  description: string;
  amount: number;
  counterparty: string;
  type: TransactionType;
};

export const CsvImportPage: React.FC = () => {
  const navigate = useNavigate();
  const { batches, importBatch } = useImportBatches();
  const { formatAmount } = useCurrency();

  const [step, setStep] = useState<1 | 2 | 3>(1);
  const [filename, setFilename] = useState<string>('bank_statement_q3.csv');
  const [parsedRows, setParsedRows] = useState<ParsedRow[]>([]);
  const [isProcessing, setIsProcessing] = useState(false);

  // Mock parse CSV text
  const parseCsvText = (text: string, name: string) => {
    setFilename(name);
    const lines = text.trim().split('\n');
    const rows: ParsedRow[] = [];

    // Skip header line
    for (let i = 1; i < lines.length; i++) {
      const line = lines[i].trim();
      if (!line) continue;
      const parts = line.split(',');
      if (parts.length >= 4) {
        const date = parts[0]?.trim() || new Date().toISOString().split('T')[0];
        const description = parts[1]?.trim() || '';
        const amount = parseFloat(parts[2]?.trim()) || 0;
        const counterparty = parts[3]?.trim() || 'Unknown';
        const rawType = parts[4]?.trim().toUpperCase();
        
        let type: TransactionType = 'EXPENSE';
        if (rawType === 'INCOME') type = 'INCOME';
        else if (rawType === 'TRANSFER_OUT') type = 'TRANSFER_OUT';
        else if (rawType === 'TRANSFER_IN') type = 'TRANSFER_IN';

        rows.push({
          date,
          description,
          amount: Math.abs(amount),
          counterparty,
          type,
        });
      }
    }

    setParsedRows(rows);
    setStep(2);
  };

  const handleFileUpload = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;

    const reader = new FileReader();
    reader.onload = (event) => {
      const content = event.target?.result as string;
      parseCsvText(content, file.name);
    };
    reader.readAsText(file);
  };

  const handleLoadSample = () => {
    parseCsvText(SAMPLE_CSV_CONTENT, 'statement_sample_september.csv');
  };

  const handleConfirmImport = () => {
    setIsProcessing(true);
    setTimeout(() => {
      importBatch(filename, parsedRows);
      setIsProcessing(false);
      setStep(3);
    }, 600);
  };

  const handleReset = () => {
    setParsedRows([]);
    setStep(1);
  };

  return (
    <div className="space-y-8 pb-16">
      {/* Header */}
      <div className="border-b border-[rgba(236,228,211,0.08)] pb-5">
        <h2 className="font-serif text-2xl font-normal text-[#ECE4D3] tracking-tight">
          CSV Statement Ingestion
        </h2>
        <p className="text-xs text-[rgba(236,228,211,0.5)] mt-1 font-sans">
          Batch parse bank statements with automatic schema mapping and classification.
        </p>
      </div>

      {/* Wizard Progress Bar */}
      <div className="flex items-center justify-between max-w-xl mx-auto font-sans text-xs">
        <div className="flex items-center gap-2">
          <span
            className={`w-6 h-6 rounded-full flex items-center justify-center font-medium ${
              step >= 1 ? 'bg-[#C2A468] text-[#15130F]' : 'bg-[#1D1B16] text-[rgba(236,228,211,0.4)]'
            }`}
          >
            1
          </span>
          <span className={step >= 1 ? 'text-[#ECE4D3] font-medium' : 'text-[rgba(236,228,211,0.4)]'}>
            Select Statement
          </span>
        </div>
        <div className="flex-1 h-px bg-[rgba(236,228,211,0.1)] mx-4" />
        <div className="flex items-center gap-2">
          <span
            className={`w-6 h-6 rounded-full flex items-center justify-center font-medium ${
              step >= 2 ? 'bg-[#C2A468] text-[#15130F]' : 'bg-[#1D1B16] text-[rgba(236,228,211,0.4)]'
            }`}
          >
            2
          </span>
          <span className={step >= 2 ? 'text-[#ECE4D3] font-medium' : 'text-[rgba(236,228,211,0.4)]'}>
            Review & Map
          </span>
        </div>
        <div className="flex-1 h-px bg-[rgba(236,228,211,0.1)] mx-4" />
        <div className="flex items-center gap-2">
          <span
            className={`w-6 h-6 rounded-full flex items-center justify-center font-medium ${
              step >= 3 ? 'bg-[#C2A468] text-[#15130F]' : 'bg-[#1D1B16] text-[rgba(236,228,211,0.4)]'
            }`}
          >
            3
          </span>
          <span className={step >= 3 ? 'text-[#ECE4D3] font-medium' : 'text-[rgba(236,228,211,0.4)]'}>
            Confirmed
          </span>
        </div>
      </div>

      {/* Step 1: Upload / Dropzone */}
      {step === 1 && (
        <div className="space-y-6">
          <Card>
            <div className="py-12 px-6 flex flex-col items-center justify-center border-2 border-dashed border-[rgba(236,228,211,0.15)] rounded-lg hover:border-[rgba(194,164,104,0.4)] transition-colors text-center bg-[#13110D]">
              <UploadCloud className="w-10 h-10 text-[#C2A468] mb-3" />
              <h3 className="font-serif text-lg text-[#ECE4D3] font-normal">
                Upload Bank Statement (.csv)
              </h3>
              <p className="text-xs text-[rgba(236,228,211,0.5)] mt-1 max-w-sm">
                Expected columns: Date, Description, Amount, Counterparty, Type (INCOME, EXPENSE, TRANSFER_OUT, TRANSFER_IN)
              </p>

              <div className="mt-6 flex flex-wrap items-center justify-center gap-3">
                <label className="cursor-pointer">
                  <input
                    type="file"
                    accept=".csv,text/csv"
                    onChange={handleFileUpload}
                    className="hidden"
                  />
                  <span className="inline-flex items-center justify-center font-sans tracking-wide transition-colors select-none rounded text-sm px-4 py-2 bg-[#C2A468] text-[#15130F] font-medium hover:bg-[#D4BA7B]">
                    Select CSV from Disk
                  </span>
                </label>

                <Button variant="secondary" onClick={handleLoadSample}>
                  Load Sample Fixture CSV
                </Button>
              </div>
            </div>
          </Card>
        </div>
      )}

      {/* Step 2: Review Parsed Rows */}
      {step === 2 && (
        <div className="space-y-6">
          <div className="flex items-center justify-between">
            <div>
              <span className="text-xs text-[rgba(236,228,211,0.5)]">Statement File:</span>
              <h3 className="font-mono text-sm text-[#ECE4D3] font-medium">{filename}</h3>
            </div>
            <div className="text-xs text-[rgba(236,228,211,0.6)] font-sans">
              <span className="text-[#C2A468] font-medium font-mono">{parsedRows.length}</span> rows parsed
            </div>
          </div>

          <Card noPadding>
            {/* Desktop Preview Table */}
            <div className="hidden md:block overflow-x-auto">
              <table className="w-full text-left font-sans text-xs border-collapse">
                <thead>
                  <tr className="border-b border-[rgba(236,228,211,0.08)] bg-[#13110D] text-[rgba(236,228,211,0.45)] uppercase tracking-wider text-[10px]">
                    <th className="py-3 px-5 font-medium">Type</th>
                    <th className="py-3 px-4 font-medium">Date</th>
                    <th className="py-3 px-4 font-medium">Counterparty</th>
                    <th className="py-3 px-4 font-medium">Description</th>
                    <th className="py-3 px-5 font-medium text-right">Amount</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-[rgba(236,228,211,0.06)]">
                  {parsedRows.map((row: ParsedRow, idx: number) => (
                    <tr key={idx} className="hover:bg-[rgba(236,228,211,0.02)]">
                      <td className="py-3 px-5">
                        <TypeDot type={row.type} />
                      </td>
                      <td className="py-3 px-4 text-[rgba(236,228,211,0.6)] tabular-nums">
                        {row.date}
                      </td>
                      <td className="py-3 px-4 font-medium text-[#ECE4D3]">
                        {row.counterparty}
                      </td>
                      <td className="py-3 px-4 text-[rgba(236,228,211,0.5)]">
                        {row.description || '—'}
                      </td>
                      <td className="py-3 px-5 text-right font-mono tabular-nums text-sm font-medium text-[#ECE4D3]">
                        {formatAmount(row.amount)}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            {/* Mobile Card Preview (No Horizontal Scrolling) */}
            <div className="md:hidden divide-y divide-[rgba(236,228,211,0.06)] font-sans text-xs">
              {parsedRows.map((row: ParsedRow, idx: number) => (
                <div key={idx} className="p-4 space-y-1.5 hover:bg-[rgba(236,228,211,0.02)]">
                  <div className="flex items-center justify-between gap-2">
                    <div className="flex items-center gap-2 min-w-0">
                      <TypeDot type={row.type} showLabel={false} />
                      <span className="font-medium text-[#ECE4D3] text-sm truncate">
                        {row.counterparty}
                      </span>
                    </div>
                    <span className="font-mono text-sm tabular-nums font-semibold text-[#ECE4D3] shrink-0">
                      {formatAmount(row.amount)}
                    </span>
                  </div>
                  <div className="flex flex-wrap items-center gap-2 text-[11px] text-[rgba(236,228,211,0.45)]">
                    <span className="uppercase font-semibold text-[rgba(236,228,211,0.4)]">
                      {row.type.replace('_', ' ')}
                    </span>
                    <span>•</span>
                    <span className="tabular-nums">{row.date}</span>
                    {row.description && (
                      <>
                        <span>•</span>
                        <span className="truncate max-w-[180px]">{row.description}</span>
                      </>
                    )}
                  </div>
                </div>
              ))}
            </div>
          </Card>

          <div className="flex items-center justify-between pt-2">
            <Button variant="ghost" onClick={handleReset}>
              Cancel & Pick Another File
            </Button>
            <Button
              variant="primary"
              onClick={handleConfirmImport}
              disabled={isProcessing}
            >
              {isProcessing ? 'Writing to Ledger...' : `Confirm & Commit ${parsedRows.length} Entries`}
            </Button>
          </div>
        </div>
      )}

      {/* Step 3: Confirmation */}
      {step === 3 && (
        <Card>
          <div className="py-12 px-6 flex flex-col items-center justify-center text-center space-y-4">
            <div className="w-12 h-12 rounded-full bg-[#5E7A5E]/20 border border-[#5E7A5E] flex items-center justify-center text-[#7A9B7A]">
              <CheckCircle2 className="w-6 h-6" />
            </div>
            <h3 className="font-serif text-2xl text-[#ECE4D3] font-normal">
              Import Completed Successfully
            </h3>
            <p className="text-xs text-[rgba(236,228,211,0.6)] max-w-md font-sans">
              All {parsedRows.length} transactions from <span className="font-mono text-[#ECE4D3]">{filename}</span> have been committed to the general ledger under a linked batch for auditability.
            </p>

            <div className="pt-4 flex items-center gap-3">
              <Button variant="secondary" onClick={() => setStep(1)}>
                Import Another Statement
              </Button>
              <Button variant="primary" onClick={() => navigate('/transactions')}>
                View in Ledger <ArrowRight className="w-4 h-4 ml-1.5" />
              </Button>
            </div>
          </div>
        </Card>
      )}

      {/* Historic Import Batches (Matching ERD entity import_batches) */}
      <Card
        title="Ingested Statement Batches"
        subtitle="Historical uploads maintained as auditable units"
        noPadding
      >
        <div className="divide-y divide-[rgba(236,228,211,0.06)] font-sans text-xs">
          {batches.map((batch: ImportBatch) => (
            <div
              key={batch.id}
              className="px-5 py-3.5 flex items-center justify-between hover:bg-[rgba(236,228,211,0.02)] transition-colors"
            >
              <div className="flex items-center gap-3">
                <FileSpreadsheet className="w-4 h-4 text-[#C2A468]" />
                <div>
                  <p className="font-medium text-[#ECE4D3]">{batch.filename}</p>
                  <p className="text-[10px] text-[rgba(236,228,211,0.4)]">
                    Batch ID: {batch.id}
                  </p>
                </div>
              </div>

              <div className="text-right">
                <span className="font-mono text-xs tabular-nums text-[#ECE4D3]">
                  {batch.rowCount} entries
                </span>
                <span className="text-[10px] text-[rgba(236,228,211,0.4)] block">
                  {batch.importedAt.split('T')[0]}
                </span>
              </div>
            </div>
          ))}
        </div>
      </Card>
    </div>
  );
};
