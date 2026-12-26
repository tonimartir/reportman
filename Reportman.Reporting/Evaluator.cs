#region Copyright
/*
 *  Report Manager:  Database Reporting tool for .Net and Mono
 *
 *     This Source Code Form is subject to the terms of the Mozilla
 *     Public License, v. 2.0. If a copy of the MPL was not distributed
 *     with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
 *
 *     Software is distributed on an "AS IS" basis,
 *     WITHOUT WARRANTY OF ANY KIND, either
 *     express or implied.  See the License for the specific
 *     language governing rights and limitations.
 *
 *  Copyright (c) 1994 - 2008 Toni Martir (toni@reportman.es)
 *  All Rights Reserved.
*/
#endregion

using System;
using System.IO;
#if REPMAN_DESIGN
using System.Drawing;
#else
#endif
using Reportman.Drawing;

namespace Reportman.Reporting
{
    /// <summary>
    /// Evaluator is an expression evaluator, it includes variable assignment and support
    /// for dataset fields, function calls are also supported
    /// </summary>
#if REPMAN_DESIGN
	[ToolboxBitmapAttribute(typeof(Evaluator), "evaluator.ico")]
#else
#endif
    public class Evaluator : System.ComponentModel.Component
    {
        /// <summary>
        /// Required variable by Designer
        /// </summary>
        private System.ComponentModel.Container components = null;

        private string FExpression;
        private bool FChecking;
        private Variant FResult;
        private bool FEvaluating;
        private EvalIdentifiers FIdentifierList;
        /// <summary>
        /// Gets the list of identifiers (variables, constants and functions) registered in the evaluator.
        /// </summary>
        public EvalIdentifiers Identifiers
        {
            get
            {
                return FIdentifierList;
            }
        }

        private EvalParser FParser;
        private DatasetAlias FAliasList;

        /// <summary>
        /// Language property is used in funtions returning localized strings
        /// </summary>
        public int Language;
        /// <summary>
        /// AliasList is used to provide access to dataset fields to the Evaluator
        /// </summary>
        public DatasetAlias AliasList
        {
            get
            {
                return FAliasList;
            }
            set
            {
                FAliasList = value;
            }
        }
        /// <summary>
        /// Checks the syntax of an expression without evaluating it: neither the variables are assigned nor
        /// the functions called, as CheckSyntax in the Delphi engine. (It went through Evaluate, which
        /// turns the checking off, so checking a:=1 assigned 1.)
        /// </summary>
        public void CheckSyntax(string atext)
        {
            if (FEvaluating)
            {
                Evaluator eval = new Evaluator();
                eval.AliasList = AliasList;
                eval.FIdentifierList = FIdentifierList;
                eval.DelphiMasks = DelphiMasks;
                eval.CheckSyntax(atext);
                return;
            }
            Expression = atext;
            FParser.Expression = FExpression;
            FChecking = true;
            try
            {
                if (FParser.Token != TokenType.Eof)
                    EvaluateExpression();
                FResult = true;
            }
            finally
            {
                FChecking = false;
            }
        }
        /// <summary>
        /// Occurs when the evaluator requires data from a dataset not currently loaded.
        /// </summary>
        public event DataNeededEvent OnDatasetNeeded;
        /// <summary>
        /// Add a variable to the evaluator
        /// </summary>
        /// <param name="name1">Variable name</param>
        /// <param name="iden">Identifier object, usually a IdenVariable typed object</param>
        public void AddVariable(string name1, EvalIdentifier iden)
        {
            iden.Name = name1.ToUpper();
            FIdentifierList.Add("M." + iden.Name, iden);
        }
        /// <summary>
        /// Addd any identifier object to the evaluator
        /// </summary>
        /// <param name="name1">Identifier name</param>
        /// <param name="iden">Identifier object</param>
		public void AddIden(string name1, EvalIdentifier iden)
        {
            iden.Name = name1.ToUpper();
            FIdentifierList.Add(iden.Name, iden);
        }
        /// <summary>
        /// Create a new variable with an initial value
        /// </summary>
        /// <param name="name1">Variable name</param>
        /// <param name="valueIni">Initial value</param>
        /// <returns></returns>
		public IdenVariable NewVariable(string name1, Variant valueIni)
        {
            IdenVariable iden;
            if (SearchIdentifier(name1) != null)
                throw new NamedException("Variable exists:" + name1, name1);
            iden = new IdenVariable(this);
            AddVariable(name1, iden);
            iden.Value = valueIni;
            return iden;
        }
        /// <summary>
        /// Looks for an identifier, returns null if not found
        /// </summary>
        /// <param name="idenname">Identifier name</param>
        /// <returns>Identifier found or null</returns>
		public EvalIdentifier SearchIdentifier(string idenname)
        {
            EvalIdentifier iden = null;
            idenname = idenname.ToUpper();
            // Looks for field in a dataset
            string sdataset, sfield;
            sdataset = "";
            sfield = idenname;
            int index = idenname.IndexOf(".");
            if (index < 0)
            {
                // If is not a funcion, can be a variable
                index = FIdentifierList.IndexOfKey(idenname);
                if (index >= 0)
                {
                    EvalIdentifier found = FIdentifierList[idenname];
                    // TIME came from the Delphi engine when reports of this one could already name a
                    // field TIME without its dataset: such a field keeps winning
                    if ((found is IdenTime) && (FAliasList != null))
                    {
                        bool duplicatedTime = false;
                        EvalIdentifier timeField = FAliasList.FindField(idenname, "", ref duplicatedTime);
                        if ((timeField != null) && !duplicatedTime)
                            return timeField;
                    }
                    return found;
                }
                sfield = idenname;
            }
            else
            {
                sdataset = idenname.Substring(0, index);
                sfield = idenname.Substring(index + 1, idenname.Length - index - 1);
                if (sdataset == "M")
                {
                    string fieldm2 = "M." + sfield;
                    if (FIdentifierList.IndexOfKey(fieldm2) >= 0)
                        return FIdentifierList["M." + sfield];
                }
            }
            if (sdataset == "")
            {
                string fieldm = "M." + sfield;
                if (FIdentifierList.IndexOfKey(fieldm) >= 0)
                    iden = FIdentifierList[fieldm];
            }
            if (FAliasList != null)
            {
                bool duplicated = false;
                EvalIdentifier idenfield = FAliasList.FindField(sfield, sdataset, ref duplicated);
                if (idenfield == null)
                {
                    if (OnDatasetNeeded != null)
                    {
                        OnDatasetNeeded(new DataNeededEventArgs(this, sdataset));
                        idenfield = FAliasList.FindField(sfield, sdataset, ref duplicated);
                    }
                }
                if (duplicated)
                    throw new NamedException("Especify variable or file:" + sfield, sfield);
                if (idenfield != null)
                {
                    if (iden != null)
                        throw new NamedException("Especify variable or file:" + sfield, sfield);
                    else
                        iden = idenfield;
                }
            }
            return iden;
        }
        private struct ParadoxGraphicHeader
        {
            public short Count;
            public short HType;
            public int Size;
        }
        /// <summary>
        /// Obtains a memory stream from an expression resulting in a file name path or
        /// a database field
        /// </summary>
        /// <param name="expre">Expression to evaluate</param>
        /// <returns>A Memory stream or null if the result is not a stream</returns>
        public MemoryStream GetStreamFromExpression(string expre)
        {
            EvalIdentifier iden = SearchIdentifier(expre);
            MemoryStream memstream = null;
            if (iden != null)
            {
                if (iden is IdenField)
                {
                    Variant avalue = iden.Value;
                    if (avalue.VarType == VariantType.Binary)
                    {
                        memstream = avalue.GetStream();
                        memstream.Seek(0, System.IO.SeekOrigin.Begin);
                        // Search for Paradox graphic header

                        if (memstream.Length > 8)
                        {
                            byte[] buf = new byte[8];
                            memstream.Read(buf, 0, 8);
                            ParadoxGraphicHeader hd = new ParadoxGraphicHeader();
                            hd.Count = StreamUtil.ByteArrayToShort(buf, 0, 2);
                            hd.HType = StreamUtil.ByteArrayToShort(buf, 2, 2);
                            hd.Size = StreamUtil.ByteArrayToInt(buf, 4, 4);
                            if ((hd.Count == 1) && (hd.HType == 0x0100))
                            {
                                MemoryStream astream = new MemoryStream();
                                buf = new byte[hd.Size];
                                int readed = memstream.Read(buf, 0, hd.Size);
                                astream.Write(buf, 0, readed);
                                memstream = astream;
                            }
                            memstream.Seek(0, System.IO.SeekOrigin.Begin);
                        }
                    }
                    else
                        if (avalue.VarType != VariantType.Null)
                        iden = null;
                }
                else
                    iden = null;
            }
            if (iden == null)
            {
                Variant avalue = EvaluateText(expre);
                if (avalue.VarType == VariantType.Binary)
                {
                    memstream = avalue.GetStream();
                }
                else
                {
                    if (avalue.VarType != VariantType.String)
                        throw new NamedException("Field or file not found:" + expre, expre);
                    System.IO.FileInfo finfo = new System.IO.FileInfo(avalue.AsString);
                    if (!finfo.Exists)
                        throw new NamedException("File not found:" + avalue.AsString, avalue.AsString);
                    memstream = new MemoryStream();
                    FileStream afile = new FileStream(avalue.AsString,
                     System.IO.FileMode.Open, System.IO.FileAccess.Read);
                    try
                    {
                        byte[] buf = new byte[120000];
                        int readed = afile.Read(buf, 0, 120000);
                        while (readed > 0)
                        {
                            memstream.Write(buf, 0, readed);
                            readed = afile.Read(buf, 0, 120000);
                        }
                    }
                    finally
                    {
                        afile.Close();
                    }
                    CheckImageFile(memstream, avalue.AsString);
                }
            }
            return memstream;
        }
        /// <summary>
        /// This property contains the last result of the evaluation of an expression
        /// </summary>
        public Variant Result
        {
            get
            {
                return FResult;
            }
        }
        private void operand(ref Variant FValue)
        {
            EvalIdentifier iden = null;
            switch (FParser.Token)
            {
                case TokenType.Symbol:
                    iden = SearchIdentifier(FParser.TokenString());
                    if (iden == null)
                        throw new EvalException(UnknownIdentifier(FParser.TokenString()),
                            FParser.SourceLine, FParser.SourcePos, "");
                    FValue = iden.Value;
                    FParser.NextToken();
                    break;
                case TokenType.String:
                    FValue = FParser.TokenString();
                    FParser.NextToken();
                    break;
                case TokenType.Integer:
                    FValue = FParser.AsInteger;
                    FParser.NextToken();
                    break;
                case TokenType.Double:
                    FValue = FParser.AsDouble;
                    FParser.NextToken();
                    break;
                case TokenType.Decimal:
                    FValue = FParser.AsDecimal;
                    FParser.NextToken();
                    break;
                case TokenType.Operator:
                    break;
                default:
                    throw new EvalException(Translator.TranslateStr(449),
                     FParser.SourceLine, FParser.SourcePos, "");

            }
        }
        private void parentesis(ref Variant FValue)
        {
            if (FParser.Token == TokenType.Operator)
            {
                string aoperator = "";
                aoperator = FParser.TokenString();
                if (aoperator == "(")
                {
                    FParser.NextToken();
                    separator(ref FValue);
                    aoperator = "";
                    if (FParser.Token == TokenType.Operator)
                        aoperator = FParser.TokenString();
                    if (aoperator != ")")
                        throw new EvalException(Translator.TranslateStr(441),
                            FParser.SourceLine, FParser.SourcePos, "");
                    else
                        FParser.NextToken();
                }
                else
                    operand(ref FValue);
            }
            else
                operand(ref FValue);
        }
        private void ExecuteIIF(ref Variant FValue)
        {
            Variant auxiliar = new Variant();
            string aoperator = "";
            if (FParser.Token == TokenType.Operator)
                aoperator = FParser.TokenString();
            // Must be followed by a parentesis
            if (aoperator != "(")
                throw new EvalException(Translator.TranslateStr(441),
                    FParser.SourceLine, FParser.SourcePos, "");
            // Decision term
            FParser.NextToken();
            separator(ref FValue);
            // Null=false
            if (FValue.IsNull)
                FValue = false;
            // Not boolean=error
            if (FValue.VarType != VariantType.Boolean && (!FChecking))
                throw new EvalException(Translator.TranslateStr(438),
                    FParser.SourceLine, FParser.SourcePos, "");
            // Next tokens
            aoperator = "";
            if (FParser.Token == TokenType.Operator)
                aoperator = FParser.TokenString();
            // Must be a ,
            if (aoperator != ",")
                throw new EvalException(Translator.TranslateStr(449),
                     FParser.SourceLine, FParser.SourcePos, "");
            FParser.NextToken();
            // Syntax check
            if (FChecking)
            {
                separator(ref FValue);
                aoperator = "";
                if (FParser.Token == TokenType.Operator)
                    aoperator = FParser.TokenString();
                // Must be a ,
                if (aoperator != ",")
                    throw new EvalException(Translator.TranslateStr(449),
                         FParser.SourceLine, FParser.SourcePos, "");
                FParser.NextToken();
                separator(ref auxiliar);

            }
            else
            {
                bool oldFChecking;
                if (FValue)
                {
                    separator(ref FValue);

                    aoperator = "";
                    if (FParser.Token == TokenType.Operator)
                        aoperator = FParser.TokenString();
                    // Must be a ,
                    if (aoperator != ",")
                        throw new EvalException(Translator.TranslateStr(449),
                             FParser.SourceLine, FParser.SourcePos, "");
                    FParser.NextToken();
                    oldFChecking = FChecking;
                    FChecking = true;
                    separator(ref auxiliar);
                    FChecking = oldFChecking;
                }
                else
                {
                    oldFChecking = FChecking;
                    FChecking = true;
                    separator(ref auxiliar);

                    aoperator = "";
                    if (FParser.Token == TokenType.Operator)
                        aoperator = FParser.TokenString();
                    // Must be a ,
                    if (aoperator != ",")
                        throw new EvalException(Translator.TranslateStr(449),
                             FParser.SourceLine, FParser.SourcePos, "");
                    FParser.NextToken();

                    FChecking = oldFChecking;
                    separator(ref FValue);
                }
            }

            aoperator = "";
            if (FParser.Token == TokenType.Operator)
                aoperator = FParser.TokenString();
            // Must be followed by a parentesis
            if (aoperator != ")")
                throw new EvalException(Translator.TranslateStr(441),
                    FParser.SourceLine, FParser.SourcePos, "");
            FParser.NextToken();
        }
        // Unary operators, NOT, unary - and functions
        private void dosign(ref Variant FValue)
        {
            string aoperator = "";
            EvalIdentifier iden = null;
            IdenFunction idenf = null;

            if (FParser.Token == TokenType.Operator)
            {
                aoperator = FParser.TokenString();
                if ((aoperator == "-") || (aoperator == "+") ||
                                                        (aoperator == "NOT") || (aoperator == "IIF"))
                    FParser.NextToken();
            }
            else
                if (FParser.Token == TokenType.Symbol)
            {
                iden = SearchIdentifier(FParser.TokenString());
                if (iden == null)
                    throw new EvalException(UnknownIdentifier(FParser.TokenString()),
                        FParser.SourceLine, FParser.SourcePos, "");
                // Process parameters
                if (iden is IdenFunction)
                {
                    idenf = (IdenFunction)iden;
                    int i;

                    if (idenf.ParamCount > 0)
                    {
                        FParser.NextToken();
                        if (FParser.Token != TokenType.Operator)
                            throw new EvalException(Translator.TranslateStr(441),
                                FParser.SourceLine, FParser.SourcePos, "");
                        if (FParser.TokenString() != "(")
                            throw new EvalException(Translator.TranslateStr(441),
                                FParser.SourceLine, FParser.SourcePos, "");
                    }
                    for (i = 0; i < idenf.ParamCount; i++)
                    {
                        FParser.NextToken();
                        // Looks for the param
                        separator(ref idenf.Params[i]);
                        // Parameter separator
                        if (idenf.ParamCount > i + 1)
                        {
                            aoperator = "";
                            if (FParser.Token == TokenType.Operator)
                                aoperator = FParser.TokenString();
                            if (aoperator != ",")
                                throw new EvalException(String.Format(Translator.TranslateStr(448), ","),
                                    FParser.SourceLine, FParser.SourcePos, "");
                        }
                    }

                    if (idenf.ParamCount > 0)
                    {
                        if (FParser.Token != TokenType.Operator)
                            throw new EvalException(Translator.TranslateStr(441),
                                FParser.SourceLine, FParser.SourcePos, "");
                        if (FParser.TokenString() != ")")
                            throw new EvalException(Translator.TranslateStr(441),
                                FParser.SourceLine, FParser.SourcePos, "");
                        FParser.NextToken();
                    }
                }
                else
                    iden = null;
                aoperator = "";
            }
            if (iden == null)
            {
                if (aoperator == "IIF")
                    ExecuteIIF(ref FValue);
                else
                    parentesis(ref FValue);
            }
            else
            {
                if (idenf.ParamCount < 1)
                    FParser.NextToken();
            }
            if (iden != null)
            {
                // Execute the function
                if (!FChecking)
                    FValue = idenf.Value;
                else
                    FValue = new Variant();
            }
            else
            {
                if (aoperator == "-")
                {
                    // A text that is a number is negated as the number
                    if (!FChecking)
                        FValue = -Variant.ExpressionOperand(FValue);
                }
                else
                    if (aoperator == "NOT")
                {
                    if (!FChecking)
                        FValue = !FValue;
                }
            }
        }
        private void mul_div(ref Variant FValue)
        {
            string aoperator;
            Variant auxiliar = new Variant();
            Variant auxiliar2 = new Variant();

            dosign(ref FValue);
            while (FParser.Token == TokenType.Operator)
            {
                aoperator = FParser.TokenString();
                if (aoperator == "*")
                {
                    FParser.NextToken();
                    auxiliar2 = FValue;
                    dosign(ref auxiliar);
                    if (!FChecking)
                    {
                        try
                        {
                            // A text that is a number is the number (Variant.ExpressionOperand)
                            FValue = Variant.ExpressionOperand(auxiliar2) * Variant.ExpressionOperand(auxiliar);
                        }
                        catch
                        {
                            throw;
                        }
                    }
                }
                else
                    if (aoperator == "/")
                {
                    FParser.NextToken();
                    auxiliar2 = FValue;
                    dosign(ref auxiliar);
                    if (!FChecking)
                    {
                        try
                        {
                            FValue = Variant.ExpressionOperand(auxiliar2) / Variant.ExpressionOperand(auxiliar);
                        }
                        catch
                        {
                            throw;
                        }
                    }
                }
                else
                    break;
            }
        }
        private void sum_diff(ref Variant FValue)
        {
            string aoperator;
            Variant auxiliar = new Variant();
            Variant auxiliar2 = new Variant();

            mul_div(ref FValue);
            while (FParser.Token == TokenType.Operator)
            {
                aoperator = FParser.TokenString();
                if (aoperator == "+")
                {
                    FParser.NextToken();
                    auxiliar2 = FValue;
                    mul_div(ref auxiliar);
                    // A number plus a text that is not a number joins both texts
                    FValue = Variant.ExpressionSum(auxiliar2, auxiliar, DelphiMasks);
                }
                else
                    if (aoperator == "-")
                {
                    FParser.NextToken();
                    auxiliar2 = FValue;
                    mul_div(ref auxiliar);
                    // A text that is a number is the number (Variant.ExpressionOperand)
                    FValue = Variant.ExpressionOperand(auxiliar2) - Variant.ExpressionOperand(auxiliar);
                }
                else
                    break;
            }
        }
        private void comparations(ref Variant FValue)
        {
            string aoperator;
            Variant auxiliar = new Variant();
            Variant auxiliar2 = new Variant();

            sum_diff(ref FValue);
            while (FParser.Token == TokenType.Operator)
            {
                aoperator = FParser.TokenString();
                if ((aoperator == "<>") || (aoperator == "><"))
                {
                    FParser.NextToken();
                    auxiliar2 = FValue;
                    sum_diff(ref auxiliar);
                    if (!FChecking)
                    {
                        if (DelphiNullComparison(aoperator, auxiliar2, auxiliar, out bool withNull))
                            FValue = withNull;
                        else
                        {
                            CoerceOperands(ref auxiliar2, ref auxiliar);
                            FValue = (auxiliar2 != auxiliar);
                        }
                    }
                }
                else
                        if ((aoperator == "==") || (aoperator == "="))
                {
                    FParser.NextToken();
                    auxiliar2 = FValue;
                    sum_diff(ref auxiliar);
                    if (!FChecking)
                    {
                        if (DelphiNullComparison(aoperator, auxiliar2, auxiliar, out bool withNull))
                            FValue = withNull;
                        else
                        {
                            CoerceOperands(ref auxiliar2, ref auxiliar);
                            FValue = (auxiliar2 == auxiliar);
                        }
                    }
                }
                else
                            if (aoperator == "<")
                {
                    FParser.NextToken();
                    auxiliar2 = FValue;
                    sum_diff(ref auxiliar);
                    if (!FChecking)
                    {
                        if (DelphiNullComparison(aoperator, auxiliar2, auxiliar, out bool withNull))
                            FValue = withNull;
                        else
                        {
                            CoerceOperands(ref auxiliar2, ref auxiliar);
                            FValue = (auxiliar2 < auxiliar);
                        }
                    }
                }
                else
                                if (aoperator == "<=")
                {
                    FParser.NextToken();
                    auxiliar2 = FValue;
                    sum_diff(ref auxiliar);
                    if (!FChecking)
                    {
                        if (DelphiNullComparison(aoperator, auxiliar2, auxiliar, out bool withNull))
                            FValue = withNull;
                        else
                        {
                            CoerceOperands(ref auxiliar2, ref auxiliar);
                            FValue = (auxiliar2 <= auxiliar);
                        }
                    }
                }
                else
                                    if (aoperator == ">")
                {
                    FParser.NextToken();
                    auxiliar2 = FValue;
                    sum_diff(ref auxiliar);
                    if (!FChecking)
                    {
                        if (DelphiNullComparison(aoperator, auxiliar2, auxiliar, out bool withNull))
                            FValue = withNull;
                        else
                        {
                            CoerceOperands(ref auxiliar2, ref auxiliar);
                            FValue = (auxiliar2 > auxiliar);
                        }
                    }
                }
                else
                                        if (aoperator == ">=")
                {
                    FParser.NextToken();
                    auxiliar2 = FValue;
                    sum_diff(ref auxiliar);
                    if (!FChecking)
                    {
                        if (DelphiNullComparison(aoperator, auxiliar2, auxiliar, out bool withNull))
                            FValue = withNull;
                        else
                        {
                            CoerceOperands(ref auxiliar2, ref auxiliar);
                            FValue = (auxiliar2 >= auxiliar);
                        }
                    }
                }
                else
                    break;
            }
        }
        /// <summary>
        /// The comparisons with Null of the Delphi engine, for a report converted from Delphi
        /// (<see cref="DelphiMasks"/>): Null is less than any value (here it is the greatest, so
        /// IIF(FIELD>0,...) of a null field took the other branch), and an empty text compared for
        /// equality with a value that is not a text is Null (ValidateNumbers of rptypeval.pas).
        /// False when the comparison has no Null: the operands are compared as always.
        /// </summary>
        private bool DelphiNullComparison(string aoperator, Variant left, Variant right, out bool result)
        {
            result = false;
            if (!DelphiMasks)
                return false;
            bool leftNull = left.IsNull;
            bool rightNull = right.IsNull;
            bool equality = (aoperator == "=") || (aoperator == "==") || (aoperator == "<>") || (aoperator == "><");
            if (equality)
            {
                if ((left.VarType == VariantType.String) && (right.VarType != VariantType.String) && (((string)left).Length == 0))
                    leftNull = true;
                if ((right.VarType == VariantType.String) && (left.VarType != VariantType.String) && (((string)right).Length == 0))
                    rightNull = true;
            }
            if (!leftNull && !rightNull)
                return false;
            if (equality)
            {
                bool equal = leftNull && rightNull;
                result = ((aoperator == "=") || (aoperator == "==")) ? equal : !equal;
                return true;
            }
            int comparison = leftNull ? (rightNull ? 0 : -1) : 1;
            switch (aoperator)
            {
                case "<": result = comparison < 0; break;
                case "<=": result = comparison <= 0; break;
                case ">": result = comparison > 0; break;
                default: result = comparison >= 0; break;
            }
            return true;
        }
        private static void CoerceOperands(ref Variant value1, ref Variant value2)
        {
            // A date and a number are compared as numbers by Variant.CompareTo (as Delphi compares a TDateTime)
            if (((value1.VarType == VariantType.DateTime) && value2.IsNumber()) ||
                ((value2.VarType == VariantType.DateTime) && value1.IsNumber()))
                return;
            if (value1.VarType != value2.VarType)
                VariantCoercion.Coercion(ref value1, ref value2);
        }
        private void logicalAND(ref Variant FValue)
        {
            // Precedes the and operator
            comparations(ref FValue);

            string aoperator = "";
            if (FParser.Token == TokenType.Operator)
                aoperator = FParser.TokenString().ToUpper();
            while (aoperator == "AND")
            {
                Variant auxiliar = new Variant();
                Variant auxiliar2 = new Variant();
                auxiliar2 = FValue;
                FParser.NextToken();
                comparations(ref auxiliar);
                // Compatible types?
                if (!FChecking)
                    FValue = (bool)auxiliar2 && (bool)auxiliar;
                aoperator = "";
                if (FParser.Token == TokenType.Operator)
                    aoperator = FParser.TokenString().ToUpper();
            }

        }
        private void logicalOR(ref Variant FValue)
        {
            // Precedes the and operator
            logicalAND(ref FValue);

            string aoperator = "";
            if (FParser.Token == TokenType.Operator)
                aoperator = FParser.TokenString().ToUpper();
            while (aoperator == "OR")
            {
                Variant auxiliar = new Variant();
                Variant auxiliar2 = new Variant();
                auxiliar2 = FValue;
                FParser.NextToken();
                logicalAND(ref auxiliar);
                // Compatible types?
                if (!FChecking)
                    FValue = (bool)auxiliar2 || (bool)auxiliar;
                aoperator = "";
                if (FParser.Token == TokenType.Operator)
                    aoperator = FParser.TokenString().ToUpper();
            }
        }
        // "Unknown identifier: X", whatever the translation ends with (some have the colon, some a
        // space, some nothing): the identifier once, after one colon and one space
        private static string UnknownIdentifier(string name)
        {
            return Translator.TranslateStr(440).TrimEnd(' ', ':', '\r') + ": " + name;
        }
        private void variables(ref Variant FValue)
        {
            EvalIdentifier iden;

            if (FParser.Token == TokenType.Symbol)
            {
                iden = SearchIdentifier(FParser.TokenString());
                if (iden == null)
                    throw new EvalException(UnknownIdentifier(FParser.TokenString()),
                        FParser.SourceLine, FParser.SourcePos, FParser.TokenString());
                else
                {
                    // Assignment operator creates a new variable
                    if (iden is IdenVariable)
                    {
                        // Looks for a :=
                        if (FParser.IsAssignment())
                        {
                            // Assign the value to it
                            FParser.NextToken();
                            FParser.NextToken();
                            // Only its own value: separator would read the rest of the list first,
                            // and a:=1;b:=2 would leave 2 in a
                            variables(ref FValue);
                            if (!FChecking)
                                (iden as IdenVariable).Value = FValue;
                            string aoperator = "";
                            if (FParser.Token == TokenType.Operator)
                                aoperator = FParser.TokenString();
                            if (aoperator == ";")
                                separator(ref FValue);
                        }
                        else
                            logicalOR(ref FValue);
                    }
                    else
                        logicalOR(ref FValue);
                }
            }
            else
                logicalOR(ref FValue);
        }
        private void separator(ref Variant FValue)
        {
            string aoperator = "";
            if (FParser.Token == TokenType.Operator)
                aoperator = FParser.TokenString();
            if (aoperator == ";")
            {
                while (aoperator == ";")
                {
                    FParser.NextToken();
                    if (FParser.Token != TokenType.Eof)
                    {
                        variables(ref FValue);
                    }
                    aoperator = "";
                    if (FParser.Token == TokenType.Operator)
                        aoperator = FParser.TokenString();
                }
            }
            else
            {
                variables(ref FValue);
                aoperator = "";
                if (FParser.Token == TokenType.Operator)
                    aoperator = FParser.TokenString();
                while (aoperator == ";")
                {
                    FParser.NextToken();
                    if (FParser.Token != TokenType.Eof)
                    {
                        variables(ref FValue);
                    }
                    aoperator = "";
                    if (FParser.Token == TokenType.Operator)
                        aoperator = FParser.TokenString();
                }
            }
        }
        private Variant EvaluateExpression()
        {
            Variant FPartial = new Variant();
            try
            {
                FEvaluating = true;
                try
                {
                    separator(ref FPartial);
                }
                finally
                {
                    FEvaluating = false;
                }
                if (FParser.Token != TokenType.Eof)
                    throw new EvalException(Translator.TranslateStr(449),
                        FParser.SourceLine, FParser.SourcePos, "");
            }
            catch (EvalException)
            {
                throw;
            }
            catch (Exception E)
            {
                throw new EvalException(E.Message,
                        FParser.SourceLine, FParser.SourcePos, "");
            }
            return FPartial;
        }
        /// <summary>
        /// Evaluates a string expression and returns the resulting Variant value.
        /// </summary>
        /// <param name="text">The raw text expression to parse and run.</param>
        /// <returns>The resulting Variant value.</returns>
        public Variant EvaluateText(string text)
        {
            if (FEvaluating)
            {
                Evaluator eval = new Evaluator();
                eval.AliasList = AliasList;
                eval.FIdentifierList = FIdentifierList;
                // The text of EVALTEXT is evaluated as the report it belongs to
                eval.DelphiMasks = DelphiMasks;
                eval.Expression = text;
                eval.Evaluate();
                return eval.Result;
            }
            else
            {
                Expression = text;
                Evaluate();
                return Result;
            }
        }
        /// <summary>
        /// Evaluates the currently configured expression string.
        /// </summary>
        /// <returns>The resulting Variant value.</returns>
        public Variant Evaluate()
        {
            FParser.Expression = FExpression;
            FChecking = false;
            if (FParser.Token == TokenType.Eof)
            {
                FResult = true;
            }
            else
                FResult = EvaluateExpression();

            return FResult;
        }
        /// <summary>
        /// Gets or sets the text representation of the expression to be evaluated.
        /// </summary>
        public string Expression
        {
            set
            {
                if (FEvaluating)
                    throw new UnNamedException(Translator.TranslateStr(450));
                FExpression = value;

            }
            get
            {
                return FExpression;
            }
        }


        /// <summary>
        /// Initializes a new instance of the Evaluator component within a designer container.
        /// </summary>
        /// <param name="container">The designer container object.</param>
        public Evaluator(System.ComponentModel.IContainer container)
        {
            //
            // Required for the designer in Windows.Forms
            //
#if REPMAN_DESIGN
			container.Add(this);
#endif
            InitializeComponent();

            //
            //
            DoInit();
        }
        private void DoInit()
        {
            FParser = new EvalParser();
            FIdentifierList = new EvalIdentifiers();
            AddIdentifiers();
        }
        /// <summary>
        /// Initializes a new instance of the Evaluator component.
        /// </summary>
        public Evaluator()
        {
            //
            // Required for the designer in Windows.Forms
            //
            InitializeComponent();

            //
            //
            DoInit();
        }
        private void AddIdentifiers()
        {
            FIdentifierList.Clear();

            FIdentifierList.Add("TRUE", new IdenTrue(this));
            FIdentifierList.Add("FALSE", new IdenFalse(this));
            FIdentifierList.Add("FALSO", new IdenFalse(this));
            FIdentifierList.Add("CIERTO", new IdenTrue(this));
            FIdentifierList.Add("UPPERCASE", new IdenUpperCase(this));
            FIdentifierList.Add("STRINGTOBIN", new IdenStringToBin(this));
            FIdentifierList.Add("DAY", new IdenDay(this));
            FIdentifierList.Add("MONTH", new IdenMonth(this));
            FIdentifierList.Add("MONTHNAME", new IdenMonthName(this));
            FIdentifierList.Add("YEAR", new IdenYear(this));
            FIdentifierList.Add("TRIM", new IdenTrim(this));
            FIdentifierList.Add("FORMATSTR", new IdenFormatStr(this));
            FIdentifierList.Add("FORMATNUM", new IdenFormatStr(this));
            FIdentifierList.Add("LEFT", new IdenLeft(this));
            FIdentifierList.Add("REPLACESTR", new IdenReplaceStr(this));
            FIdentifierList.Add("RIGHT", new IdenRight(this));
            FIdentifierList.Add("LENGTH", new IdenLength(this));
            FIdentifierList.Add("POS", new IdenPos(this));
            FIdentifierList.Add("SUBSTR", new IdenSubStr(this));
            FIdentifierList.Add("LOWERCASE", new IdenLowerCase(this));
            FIdentifierList.Add("STR", new IdenStr(this));
            FIdentifierList.Add("FILEEXISTS", new IdenFileExists(this));
            FIdentifierList.Add("NULL", new IdenNull(this));
            FIdentifierList.Add("TODAY", new IdenToday(this));
            FIdentifierList.Add("NOW", new IdenNow(this));
            FIdentifierList.Add("SIN", new IdenSinus(this));
            FIdentifierList.Add("MAX", new IdenMax(this));
            FIdentifierList.Add("ISINTEGER", new IdenIsInteger(this));
            FIdentifierList.Add("ISNUMERIC", new IdenIsNumeric(this));
            FIdentifierList.Add("ISVALIDDATETIME", new IdenIsValidDateTime(this));
            FIdentifierList.Add("CHECKEXPRESSION", new IdenCheckExpression(this));
            FIdentifierList.Add("FLOATTODATETIME", new IdenFloatToDateTime(this));
            FIdentifierList.Add("ROUND", new IdenRound(this));
            FIdentifierList.Add("ROUNDTOINTEGER", new IdenRoundToInteger(this));
            FIdentifierList.Add("ABS", new IdenAbs(this));
            FIdentifierList.Add("COMPAREVALUE", new IdenCompareValue(this));
            FIdentifierList.Add("INT", new IdenInt(this));
            FIdentifierList.Add("VAL", new IdenVal(this));
            FIdentifierList.Add("MOD", new IdenModul(this));
            FIdentifierList.Add("EVALTEXT", new IdenEvalText(this));
            FIdentifierList.Add("NUMTOTEXT", new IdenNumToText(this));
            // The functions of the Delphi engine (EvalFunctionsDelphi.cs)
            FIdentifierList.Add("TIME", new IdenTime(this));
            FIdentifierList.Add("SQRT", new IdenSqrt(this));
            FIdentifierList.Add("ASC2", new IdenAsc2(this));
            FIdentifierList.Add("CHSTOCHT", new IdenChineseConversion(this, true));
            FIdentifierList.Add("CHTTOCHS", new IdenChineseConversion(this, false));
            FIdentifierList.Add("IDENTEXISTS", new IdenIdentExists(this));
            FIdentifierList.Add("GETINIVALUE", new IdenGetIniValue(this));
            FIdentifierList.Add("DECODE64", new IdenDecode64(this));
            FIdentifierList.Add("LOADFILE", new IdenLoadFile(this));
            FIdentifierList.Add("FORMATMASK", new IdenFormatMask(this));
            FIdentifierList.Add("HOURMINSEC", new IdenHourMinSec(this));
            FIdentifierList.Add("UTF8TOWIDESTRING", new IdenUtf8ToWideString(this));
        }

        /// <summary>
        /// LOADFILE and GETINIVALUE may read files of this computer (false by default). A report is a
        /// file anybody who designs can write, so a server that runs reports of others leaves it off;
        /// a desktop program that runs its own reports can turn it on, as the Delphi engine has it.
        /// </summary>
        public static bool AllowFileFunctions;
        /// <summary>
        /// The datasets that read a file (MyBaseFilename) and the images given by a file name may read any
        /// file of this computer (true by default, as a desktop program runs its own reports). A server that
        /// runs reports of others turns it off: a dataset does not read files, and a file given as an image
        /// is only read when it is an image.
        /// </summary>
        public static bool AllowReportFiles = true;
        /// <summary>
        /// The report of the evaluator was converted from Delphi (<see cref="BaseReport.ConvertedFromDelphi"/>):
        /// FORMATSTR formats with the masks of Delphi, and the operators and functions that give
        /// another result in the Delphi engine give that one (the comparisons with Null, the text of
        /// a number in STR and in a + with a text, REPLACESTR, SUBSTR, MONTHNAME, VAL, ISNUMERIC).
        /// </summary>
        public bool DelphiMasks;

        internal static void CheckDatasetFile(string alias)
        {
            if (!AllowReportFiles)
                throw new NamedException("The dataset " + alias + " reads a file, and the reports cannot read files here (Evaluator.AllowReportFiles)", alias);
        }

        // The file of an image: anything else is said as a file that is not there
        private static void CheckImageFile(MemoryStream file, string fileName)
        {
            if (!AllowReportFiles && !IsImage(file.ToArray()))
                throw new NamedException("File not found:" + fileName, fileName);
        }

        // BMP, JPEG, PNG, GIF, TIFF, ICO, WEBP, WMF and EMF, by how they begin
        private static bool IsImage(byte[] b)
        {
            if (b.Length < 12)
                return false;
            return (b[0] == 'B' && b[1] == 'M' && b[6] == 0 && b[7] == 0 && b[8] == 0 && b[9] == 0)
                || (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
                || (b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G' && b[4] == 0x0D && b[5] == 0x0A)
                || (b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8' && (b[4] == '7' || b[4] == '9') && b[5] == 'a')
                || (b[0] == 'I' && b[1] == 'I' && b[2] == 42 && b[3] == 0)
                || (b[0] == 'M' && b[1] == 'M' && b[2] == 0 && b[3] == 42)
                || (b[0] == 0 && b[1] == 0 && b[2] == 1 && b[3] == 0 && b[5] == 0)
                || (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P')
                || (b[0] == 0xD7 && b[1] == 0xCD && b[2] == 0xC6 && b[3] == 0x9A)
                || (b.Length > 44 && b[0] == 1 && b[1] == 0 && b[2] == 0 && b[3] == 0 && b[40] == ' ' && b[41] == 'E' && b[42] == 'M' && b[43] == 'F');
        }

        internal static void CheckFileFunctions(string name)
        {
            if (!AllowFileFunctions)
                throw new NamedException("Reading files from expressions is not allowed (Evaluator.AllowFileFunctions): " + name, name);
        }

        /// <summary> 
        /// Cleanup resources
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            try
            {
                if (disposing)
                {
                    if (components != null)
                    {
                        components.Dispose();
                    }
                }
            }
            finally
            {
                base.Dispose(disposing);
            }
        }


        #region Generated code by Desginer
        /// <summary>
        /// Required for the designer in Windows.Forms
        /// </summary>
        private void InitializeComponent()
        {

        }
        #endregion
    }
    /// <summary>
    /// Callback raised by the <see cref="Evaluator"/> when a referenced dataset is not yet
    /// available, giving the host a chance to open or supply it before field resolution retries.
    /// </summary>
    public delegate void DataNeededEvent(DataNeededEventArgs args);
    /// <summary>
    /// Arguments for the <see cref="DataNeededEvent"/>, carrying the originating
    /// <see cref="Evaluator"/> and the name of the dataset that needs to be provided.
    /// </summary>
    public class DataNeededEventArgs
    {
        /// <summary>
        /// The name of the missing dataset requested by the evaluator.
        /// </summary>
        public string Dataset;
        /// <summary>
        /// The originating Evaluator instance that triggered this request event.
        /// </summary>
        public Evaluator Evaluator;
        /// <summary>
        /// Initializes a new instance of the DataNeededEventArgs class.
        /// </summary>
        /// <param name="neval">The originating Evaluator.</param>
        /// <param name="ndataset">The dataset name.</param>
        public DataNeededEventArgs(Evaluator neval, string ndataset)
        {
            Evaluator = neval;
            Dataset = ndataset;
        }
    }
}
